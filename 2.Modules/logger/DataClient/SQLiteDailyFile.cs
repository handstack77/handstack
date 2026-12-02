using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using logger.Entity;

using Serilog;

namespace logger.DataClient
{
    /// <summary>
    /// 날짜별 SQLite 파일의 경로 규칙을 해석합니다.
    /// ConnectionString의 file: 경로에 {yyyyMMdd}가 있으면 그 자리에 날짜를 넣고,
    /// 없으면 확장자 앞에 _yyyyMMdd를 붙입니다. (transact.db -> transact_20261202.db)
    /// </summary>
    internal sealed class SQLiteDailyLayout
    {
        public const string DateToken = "{yyyyMMdd}";
        public const string DateFormat = "yyyyMMdd";

        private readonly string[] items;
        private readonly int pathItemIndex;
        private readonly string pathHead;
        private readonly string pathPrefix;
        private readonly string pathSuffix;

        private SQLiteDailyLayout(string[] items, int pathItemIndex, string pathHead, string pathPrefix, string pathSuffix)
        {
            this.items = items;
            this.pathItemIndex = pathItemIndex;
            this.pathHead = pathHead;
            this.pathPrefix = pathPrefix;
            this.pathSuffix = pathSuffix;
        }

        /// <summary>날짜 파일이 있는 폴더입니다.</summary>
        public string DirectoryPath
        {
            get
            {
                var directory = Path.GetDirectoryName(pathPrefix);
                return string.IsNullOrEmpty(directory) == true ? "." : directory;
            }
        }

        /// <summary>날짜 앞의 파일명 접두어입니다. (예: transact_)</summary>
        public string FilePrefix => Path.GetFileName(pathPrefix);

        public string FileSuffix => pathSuffix;

        public static SQLiteDailyLayout? Parse(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString) == true)
            {
                return null;
            }

            var items = connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < items.Length; i++)
            {
                var offset = items[i].IndexOf("file:", StringComparison.OrdinalIgnoreCase);
                if (offset < 0)
                {
                    continue;
                }

                var head = items[i][..(offset + "file:".Length)];
                var path = items[i][(offset + "file:".Length)..].Replace("\\", "/");
                if (string.IsNullOrWhiteSpace(path) == true)
                {
                    return null;
                }

                string prefix;
                string suffix;
                var tokenIndex = path.IndexOf(DateToken, StringComparison.Ordinal);
                if (tokenIndex >= 0)
                {
                    prefix = path[..tokenIndex];
                    suffix = path[(tokenIndex + DateToken.Length)..];
                }
                else
                {
                    var extension = Path.GetExtension(path);
                    if (string.IsNullOrEmpty(extension) == true)
                    {
                        extension = ".db";
                    }

                    prefix = path[..(path.Length - Path.GetExtension(path).Length)] + "_";
                    suffix = extension;
                }

                // 날짜가 폴더명 중간에 들어가거나 템플릿이 두 번 나오는 형태는 지원하지 않습니다.
                if (suffix.Contains('/') == true || suffix.Contains(DateToken, StringComparison.Ordinal) == true)
                {
                    return null;
                }

                return new SQLiteDailyLayout(items, i, head, prefix, suffix);
            }

            return null;
        }

        public string PathFor(DateTime date)
        {
            return pathPrefix + date.ToString(DateFormat, CultureInfo.InvariantCulture) + pathSuffix;
        }

        /// <summary>해당 날짜 파일에 연결하는 연결 문자열입니다. 날짜별 파일은 WAL 모드로 연결합니다.</summary>
        public string ConnectionStringFor(DateTime date)
        {
            var result = (string[])items.Clone();
            result[pathItemIndex] = pathHead + PathFor(date);

            var list = result.ToList();
            ReplaceOrAdd(list, "JournalMode", "Journal Mode=Wal", true);
            ReplaceOrAdd(list, "Synchronous", "Synchronous=Full", false);
            ReplaceOrAdd(list, "BusyTimeout", "BusyTimeout=5000", false);

            return string.Join(";", list) + ";";
        }

        public string ArchiveFileName(DateTime date)
        {
            return FilePrefix + date.ToString(DateFormat, CultureInfo.InvariantCulture) + ".zip";
        }

        /// <summary>폴더에 실제로 존재하는 날짜별 SQLite 파일을 날짜 내림차순으로 반환합니다.</summary>
        public List<(DateTime Date, string Path)> ListFiles()
        {
            var result = new List<(DateTime Date, string Path)>();
            if (Directory.Exists(DirectoryPath) == false)
            {
                return result;
            }

            foreach (var path in Directory.EnumerateFiles(DirectoryPath, FilePrefix + "*" + FileSuffix))
            {
                if (TryParseDate(Path.GetFileName(path), FilePrefix, FileSuffix, out var date) == true)
                {
                    result.Add((date, path));
                }
            }

            result.Sort((left, right) => right.Date.CompareTo(left.Date));
            return result;
        }

        /// <summary>압축 보관 폴더(archive)에 있는 압축본을 날짜 오름차순으로 반환합니다.</summary>
        public List<(DateTime Date, string Path)> ListArchives(string archiveDirectory)
        {
            var result = new List<(DateTime Date, string Path)>();
            if (Directory.Exists(archiveDirectory) == false)
            {
                return result;
            }

            foreach (var path in Directory.EnumerateFiles(archiveDirectory, FilePrefix + "*.zip"))
            {
                if (TryParseDate(Path.GetFileName(path), FilePrefix, ".zip", out var date) == true)
                {
                    result.Add((date, path));
                }
            }

            result.Sort((left, right) => left.Date.CompareTo(right.Date));
            return result;
        }

        public static bool TryParseDate(string fileName, string prefix, string suffix, out DateTime date)
        {
            date = default;
            if (fileName.Length != prefix.Length + DateFormat.Length + suffix.Length
                || fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == false
                || fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == false)
            {
                return false;
            }

            var text = fileName.Substring(prefix.Length, DateFormat.Length);
            return text.All(char.IsAsciiDigit) == true
                && DateTime.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }

        private static void ReplaceOrAdd(List<string> items, string normalizedKey, string value, bool forceReplace)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var separator = items[i].IndexOf('=');
                if (separator < 0)
                {
                    continue;
                }

                var key = items[i][..separator].Replace(" ", string.Empty);
                if (string.Equals(key, normalizedKey, StringComparison.OrdinalIgnoreCase) == true)
                {
                    if (forceReplace == true)
                    {
                        items[i] = value;
                    }

                    return;
                }
            }

            items.Add(value);
        }
    }

    internal static class SQLiteDailyFile
    {
        private static readonly object ensureLock = new();
        private static readonly ConcurrentDictionary<string, bool> initializedFiles = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, DateTime> warnedAt = new(StringComparer.Ordinal);

        /// <summary>module.json 설정을 점검하고, 사용할 수 없는 값은 안전한 값으로 보정합니다.</summary>
        public static void Normalize(DataSource dataSource)
        {
            if (string.Equals(dataSource.DataProvider, "SQLite", StringComparison.OrdinalIgnoreCase) == false)
            {
                return;
            }

            if (dataSource.IsDailyFileRotation() == false)
            {
                Log.Logger.Error("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} ConnectionString 의 file: 경로를 해석할 수 없어 날짜별 파일 관리(압축·삭제)를 적용하지 않고 단일 파일로 동작합니다. 예) URI=file:../sqlite/HDS/logger/transact.db; ({SQLiteDailyLayout.DateToken} 는 파일명에만 사용 가능)", "SQLiteDailyFile/Normalize");
                return;
            }

            if (TryParseArchiveTime(dataSource.SQLiteArchiveTime, out _) == false)
            {
                Log.Logger.Warning("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} SQLiteArchiveTime='{dataSource.SQLiteArchiveTime}' 형식(HH:mm) 확인 필요. 00:10 으로 보정합니다", "SQLiteDailyFile/Normalize");
                dataSource.SQLiteArchiveTime = "00:10";
            }

            if (dataSource.SQLiteKeepDays < 1)
            {
                Log.Logger.Warning("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} SQLiteKeepDays={dataSource.SQLiteKeepDays} 는 1 이상이어야 하므로 7 로 보정합니다", "SQLiteDailyFile/Normalize");
                dataSource.SQLiteKeepDays = 7;
            }

            if (dataSource.SQLiteDeleteAfterDays < 0)
            {
                Log.Logger.Warning("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} SQLiteDeleteAfterDays={dataSource.SQLiteDeleteAfterDays} 는 음수일 수 없으므로 0(압축본 삭제 안 함)으로 보정합니다", "SQLiteDailyFile/Normalize");
                dataSource.SQLiteDeleteAfterDays = 0;
            }
            else if (dataSource.SQLiteDeleteAfterDays > 0 && dataSource.SQLiteDeleteAfterDays <= dataSource.SQLiteKeepDays)
            {
                var corrected = dataSource.SQLiteKeepDays + 1;
                Log.Logger.Warning("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} SQLiteDeleteAfterDays({dataSource.SQLiteDeleteAfterDays}) 가 SQLiteKeepDays({dataSource.SQLiteKeepDays}) 이하이면 압축본이 만들어지자마자 삭제되므로 {corrected} 로 보정합니다", "SQLiteDailyFile/Normalize");
                dataSource.SQLiteDeleteAfterDays = corrected;
            }
        }

        /// <summary>오늘을 포함해 SQLite 로 유지하는 첫 날짜입니다.</summary>
        public static DateTime KeepStartDate(DataSource dataSource, DateTime today)
        {
            return today.Date.AddDays(-(Math.Max(1, dataSource.SQLiteKeepDays) - 1));
        }

        public static bool TryParseArchiveTime(string? value, out TimeSpan result)
        {
            return TimeSpan.TryParseExact(value, "hh\\:mm", CultureInfo.InvariantCulture, out result);
        }

        public static bool TryParseLogTime(string? value, out DateTime result)
        {
            return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
        }

        /// <summary>
        /// 로그를 저장할 날짜 파일을 준비하고 연결 문자열을 반환합니다.
        /// 보관 범위(SQLiteKeepDays)보다 오래된 로그는 압축된 날짜를 다시 만들지 않도록 null 을 반환합니다.
        /// </summary>
        public static string? PrepareInsert(DataSource dataSource, string? createdAt, DateTime now)
        {
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)
                ?? throw new InvalidOperationException($"ApplicationID: {dataSource.ApplicationID} ConnectionString 의 file: 경로 확인 필요");

            var date = TryParseLogTime(createdAt, out var createdTime) == true ? createdTime.Date : now.Date;
            if (date > now.Date)
            {
                date = now.Date;
            }

            if (date < KeepStartDate(dataSource, now))
            {
                Warn(dataSource.ApplicationID + "/insert", $"ApplicationID: {dataSource.ApplicationID} CreatedAt={createdAt} 는 SQLite 보관 범위({KeepStartDate(dataSource, now):yyyy-MM-dd} 이후)를 벗어나 저장하지 않습니다", "SQLiteDailyFile/PrepareInsert");
                return null;
            }

            EnsureDayTable(dataSource, layout, date);
            return layout.ConnectionStringFor(date);
        }

        public static void EnsureDayTable(DataSource dataSource, DateTime date)
        {
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)
                ?? throw new InvalidOperationException($"ApplicationID: {dataSource.ApplicationID} ConnectionString 의 file: 경로 확인 필요");
            EnsureDayTable(dataSource, layout, date);
        }

        private static void EnsureDayTable(DataSource dataSource, SQLiteDailyLayout layout, DateTime date)
        {
            var path = layout.PathFor(date);
            var key = Path.GetFullPath(path);
            if (File.Exists(path) == true && initializedFiles.ContainsKey(key) == true)
            {
                return;
            }

            lock (ensureLock)
            {
                if (File.Exists(path) == false)
                {
                    initializedFiles.TryRemove(key, out _);
                }

                if (initializedFiles.ContainsKey(key) == true)
                {
                    return;
                }

                var dayDataSource = dataSource with { ConnectionString = layout.ConnectionStringFor(date) };
                ModuleInitializer.CreateNotExistTable(dayDataSource);
                initializedFiles[key] = true;
            }
        }

        /// <summary>1분에 한 번만 같은 종류의 경고를 남겨 로그가 넘치지 않게 합니다.</summary>
        public static void Warn(string key, string message, string category)
        {
            var now = DateTime.Now;
            if (warnedAt.TryGetValue(key, out var last) == true && (now - last).TotalSeconds < 60)
            {
                return;
            }

            warnedAt[key] = now;
            Log.Logger.Warning("[{LogCategory}] " + message, category);
        }
    }
}
