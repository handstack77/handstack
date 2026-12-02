using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

using logger.Entity;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Serilog;

namespace logger.DataClient
{
    internal sealed record SQLiteArchiveResult(int Archived, int Failed, int DeletedArchives);

    /// <summary>
    /// 날짜별 SQLite 파일을 보관 일수(SQLiteKeepDays) 이후 zip 으로 압축하고,
    /// 압축본을 로그 발생일 기준 SQLiteDeleteAfterDays 가 지나면 삭제합니다.
    /// 원본 SQLite 는 압축본을 다시 읽어 해시까지 일치함을 확인한 뒤에만 삭제합니다.
    /// </summary>
    internal static class SQLiteDailyArchiver
    {
        public const string ArchiveFolderName = "archive";
        private const int BufferSize = 81920;
        private const long FreeSpaceMargin = 64L * 1024 * 1024;
        private static readonly Regex SafeTableName = new("^[A-Za-z0-9_]+$", RegexOptions.Compiled);

        public static string ArchiveDirectory(SQLiteDailyLayout layout)
        {
            return Path.Combine(layout.DirectoryPath, ArchiveFolderName);
        }

        public static SQLiteArchiveResult Run(DataSource dataSource, DateTime now, CancellationToken cancellationToken)
        {
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString);
            if (layout == null)
            {
                Log.Logger.Error("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} ConnectionString 의 file: 경로 확인 필요", "SQLiteDailyArchiver/Run");
                return new SQLiteArchiveResult(0, 1, 0);
            }

            var archived = 0;
            var failed = 0;
            var keepStart = SQLiteDailyFile.KeepStartDate(dataSource, now);
            var archiveDirectory = ArchiveDirectory(layout);

            // 오래된 날짜부터 처리하고, 한 날짜가 실패하면 그 뒤 날짜는 건드리지 않고 다음 실행에서 다시 시도합니다.
            foreach (var file in layout.ListFiles().Where(item => item.Date < keepStart).OrderBy(item => item.Date))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    ArchiveOne(dataSource, layout, file.Date, file.Path, archiveDirectory);
                    archived++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    failed++;
                    Log.Logger.Error(exception, "[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} {file.Path} 압축 실패. 원본은 유지하고 다음 실행에서 다시 시도합니다", "SQLiteDailyArchiver/Run");
                    break;
                }
            }

            var deleted = DeleteExpiredArchives(dataSource, layout, archiveDirectory, now);
            return new SQLiteArchiveResult(archived, failed, deleted);
        }

        private static int DeleteExpiredArchives(DataSource dataSource, SQLiteDailyLayout layout, string archiveDirectory, DateTime now)
        {
            var deleted = 0;
            if (Directory.Exists(archiveDirectory) == false)
            {
                return deleted;
            }

            if (dataSource.SQLiteDeleteAfterDays > 0)
            {
                var cutoff = now.Date.AddDays(-dataSource.SQLiteDeleteAfterDays);
                foreach (var archive in layout.ListArchives(archiveDirectory).Where(item => item.Date < cutoff))
                {
                    try
                    {
                        File.Delete(archive.Path);
                        deleted++;
                        Log.Logger.Information("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} 보관 기간({dataSource.SQLiteDeleteAfterDays}일)이 지난 압축본 삭제: {archive.Path}", "SQLiteDailyArchiver/DeleteExpiredArchives");
                    }
                    catch (Exception exception)
                    {
                        Log.Logger.Error(exception, "[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} 압축본 삭제 실패: {archive.Path}", "SQLiteDailyArchiver/DeleteExpiredArchives");
                    }
                }
            }

            // 중간에 중단된 임시 압축 파일은 하루가 지나면 정리합니다.
            foreach (var temporary in Directory.EnumerateFiles(archiveDirectory, layout.FilePrefix + "*.zip.tmp"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(temporary) < DateTime.UtcNow.AddDays(-1))
                    {
                        File.Delete(temporary);
                    }
                }
                catch (Exception exception)
                {
                    Log.Logger.Warning(exception, "[{LogCategory}] " + $"임시 압축 파일 삭제 실패: {temporary}", "SQLiteDailyArchiver/DeleteExpiredArchives");
                }
            }

            return deleted;
        }

        private static void ArchiveOne(DataSource dataSource, SQLiteDailyLayout layout, DateTime date, string databasePath, string archiveDirectory)
        {
            var zipPath = Path.Combine(archiveDirectory, layout.ArchiveFileName(date));
            var temporaryPath = zipPath + ".tmp";
            var entryName = Path.GetFileName(databasePath);

            Directory.CreateDirectory(archiveDirectory);

            // 1. WAL 반영, 무결성, 건수 확인
            var rowCount = PrepareDatabase(dataSource.TableName, databasePath);

            // 2. 다른 프로세스/연결이 사용 중이면 이번에는 건너뛰고 다음 실행에서 다시 시도
            using (new FileStream(databasePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
            }

            var walPath = databasePath + "-wal";
            if (File.Exists(walPath) == true && new FileInfo(walPath).Length > 0)
            {
                throw new IOException($"WAL 파일에 반영되지 않은 데이터가 있습니다: {walPath}");
            }

            var original = new FileInfo(databasePath);
            var length = original.Length;
            var lastWriteUtc = original.LastWriteTimeUtc;
            var hash = ComputeSha256(databasePath);

            // 3. 이미 압축본이 있으면 덮어쓰지 않고 내용이 같은지만 확인
            if (File.Exists(zipPath) == true)
            {
                if (VerifyZip(zipPath, entryName, length, hash, requireManifest: false) == false)
                {
                    throw new IOException($"기존 압축본과 원본이 일치하지 않아 중단합니다: {zipPath}");
                }

                DeleteDatabaseFiles(databasePath);
                Log.Logger.Information("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} 기존 압축본 확인 후 원본 삭제: {databasePath}", "SQLiteDailyArchiver/ArchiveOne");
                return;
            }

            EnsureFreeSpace(archiveDirectory, length);

            try
            {
                if (File.Exists(temporaryPath) == true)
                {
                    File.Delete(temporaryPath);
                }

                // 4. 임시 이름으로 압축 후 다시 읽어 검증
                WriteZip(temporaryPath, databasePath, entryName, lastWriteUtc, BuildManifest(dataSource, date, entryName, length, hash, rowCount));
                if (VerifyZip(temporaryPath, entryName, length, hash, requireManifest: true) == false)
                {
                    throw new IOException($"압축본 검증에 실패했습니다: {temporaryPath}");
                }

                // 5. 압축하는 동안 원본이 바뀌지 않았는지 확인한 뒤 확정(덮어쓰지 않음)
                original.Refresh();
                if (original.Length != length || original.LastWriteTimeUtc != lastWriteUtc)
                {
                    throw new IOException($"압축 중 원본이 변경되었습니다: {databasePath}");
                }

                File.Move(temporaryPath, zipPath);
            }
            catch
            {
                TryDelete(temporaryPath);
                throw;
            }

            // 6. 검증된 압축본이 확정된 뒤에만 원본 삭제
            DeleteDatabaseFiles(databasePath);
            Log.Logger.Information("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} 압축 완료: {databasePath} ({length:N0} bytes, {rowCount:N0} rows) -> {zipPath}", "SQLiteDailyArchiver/ArchiveOne");
        }

        private static long PrepareDatabase(string tableName, string databasePath)
        {
            if (SafeTableName.IsMatch(tableName) == false)
            {
                throw new InvalidOperationException($"TableName 확인 필요: {tableName}");
            }

            var connectionString = new SQLiteConnectionStringBuilder
            {
                DataSource = databasePath,
                Version = 3,
                FailIfMissing = true,
                Pooling = false
            }.ConnectionString;

            using var connection = new SQLiteConnection(connectionString);
            connection.Open();

            using (var checkpoint = connection.CreateCommand())
            {
                checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                checkpoint.ExecuteNonQuery();
            }

            using (var integrity = connection.CreateCommand())
            {
                integrity.CommandText = "PRAGMA integrity_check;";
                var integrityResult = Convert.ToString(integrity.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (string.Equals(integrityResult, "ok", StringComparison.OrdinalIgnoreCase) == false)
                {
                    throw new InvalidDataException($"SQLite integrity_check 실패: {databasePath} ({integrityResult})");
                }
            }

            using var count = connection.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM \"{tableName}\";";
            return Convert.ToInt64(count.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static string BuildManifest(DataSource dataSource, DateTime date, string entryName, long length, string hash, long rowCount)
        {
            return JsonConvert.SerializeObject(new
            {
                Format = "HandStack.logger.SQLiteDaily/1",
                dataSource.ApplicationID,
                dataSource.TableName,
                Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                OriginalFileName = entryName,
                OriginalSize = length,
                Sha256 = hash,
                RowCount = rowCount,
                ArchivedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            }, Formatting.Indented);
        }

        private static void WriteZip(string zipPath, string databasePath, string entryName, DateTime lastWriteUtc, string manifest)
        {
            using var zipStream = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.None);
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(lastWriteUtc, TimeSpan.Zero);
                using (var entryStream = entry.Open())
                using (var source = new FileStream(databasePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
                {
                    source.CopyTo(entryStream, BufferSize);
                }

                var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Optimal);
                using var manifestStream = manifestEntry.Open();
                var bytes = new UTF8Encoding(false).GetBytes(manifest);
                manifestStream.Write(bytes, 0, bytes.Length);
            }

            zipStream.Flush(true);
        }

        private static bool VerifyZip(string zipPath, string entryName, long expectedLength, string expectedHash, bool requireManifest)
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry(entryName);
            if (entry == null || entry.Length != expectedLength)
            {
                return false;
            }

            using (var stream = entry.Open())
            {
                if (string.Equals(ComputeSha256(stream), expectedHash, StringComparison.OrdinalIgnoreCase) == false)
                {
                    return false;
                }
            }

            var manifestEntry = archive.GetEntry("manifest.json");
            if (manifestEntry == null)
            {
                return requireManifest == false;
            }

            using var manifestStream = manifestEntry.Open();
            using var reader = new StreamReader(manifestStream, Encoding.UTF8);
            var manifest = JObject.Parse(reader.ReadToEnd());
            return string.Equals(manifest.Value<string>("Sha256"), expectedHash, StringComparison.OrdinalIgnoreCase) == true
                && manifest.Value<long?>("OriginalSize") == expectedLength;
        }

        private static string ComputeSha256(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan);
            return ComputeSha256(stream);
        }

        private static string ComputeSha256(Stream stream)
        {
            using var sha256 = SHA256.Create();
            return Convert.ToHexString(sha256.ComputeHash(stream));
        }

        private static void EnsureFreeSpace(string archiveDirectory, long requiredLength)
        {
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(archiveDirectory));
                if (string.IsNullOrEmpty(root) == true)
                {
                    return;
                }

                var available = new DriveInfo(root).AvailableFreeSpace;
                if (available < requiredLength + FreeSpaceMargin)
                {
                    throw new IOException($"압축 폴더의 여유 공간이 부족합니다. 필요 {requiredLength + FreeSpaceMargin:N0} bytes, 가용 {available:N0} bytes: {archiveDirectory}");
                }
            }
            catch (IOException)
            {
                throw;
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or UnauthorizedAccessException)
            {
                // 여유 공간을 알 수 없는 경로(UNC 등)는 확인을 건너뜁니다. 쓰기 실패 시 원본은 유지됩니다.
            }
        }

        private static void DeleteDatabaseFiles(string databasePath)
        {
            File.Delete(databasePath);
            TryDelete(databasePath + "-wal");
            TryDelete(databasePath + "-shm");
            TryDelete(databasePath + "-journal");
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path) == true)
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
