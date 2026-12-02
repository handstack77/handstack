using System;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using HandStack.Web.MessageContract.Message;

using logger.DataClient;
using logger.Entity;

using Polly;

using Serilog;

using Xunit;

namespace Logger.Tests
{
    [CollectionDefinition("SQLiteDaily", DisableParallelization = true)]
    public class SQLiteDailyCollection
    {
    }

    [Collection("SQLiteDaily")]
    public sealed class SQLiteDailyFileTests : IDisposable
    {
        private const string ApplicationID = "DAILY";
        private readonly string root = Path.Combine(Path.GetTempPath(), "logger-daily-" + Guid.NewGuid().ToString("N"));

        public SQLiteDailyFileTests()
        {
            Directory.CreateDirectory(root);
            ModuleConfiguration.ModuleBasePath = FindLoggerModuleDirectory();
        }

        public void Dispose()
        {
            SQLiteConnection.ClearAllPools();
            ModuleConfiguration.DataSource.Clear();
            ModuleConfiguration.ApplicationIDCircuitBreakers.Clear();
            try
            {
                Directory.Delete(root, true);
            }
            catch
            {
            }
        }

        private static string FindLoggerModuleDirectory()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, "2.Modules", "logger");
                if (Directory.Exists(Path.Combine(candidate, "SQL")) == true)
                {
                    return candidate;
                }
            }

            throw new DirectoryNotFoundException("2.Modules/logger/SQL 폴더를 찾지 못했습니다.");
        }

        private DataSource DailySource(int keepDays = 7, int deleteAfterDays = 30)
        {
            var dataSource = new DataSource
            {
                ApplicationID = ApplicationID,
                TableName = "TransactLog",
                DataProvider = "SQLite",
                ConnectionString = $"URI=file:{root.Replace('\\', '/')}/sqlite/transact.db;Journal Mode=Off;BinaryGUID=False;DateTimeFormat=Ticks;Version=3;",
                SQLiteKeepDays = keepDays,
                SQLiteDeleteAfterDays = deleteAfterDays
            };
            SQLiteDailyFile.Normalize(dataSource);
            return dataSource;
        }

        private LoggerClient CreateClient(DataSource dataSource)
        {
            ModuleConfiguration.DataSource.Clear();
            ModuleConfiguration.DataSource.Add(dataSource);
            ModuleConfiguration.ApplicationIDCircuitBreakers[dataSource.ApplicationID] = new ApplicationCircuitBreakerPolicy
            {
                ApplicationCircuitBreaker = Policy.Handle<Exception>().CircuitBreaker(1, TimeSpan.FromSeconds(30)),
                ApplicationCircuitState = Polly.CircuitBreaker.CircuitState.Closed
            };

            return new LoggerClient(new LoggerConfiguration().CreateLogger());
        }

        private static LogMessage Message(DateTime createdAt, string text)
        {
            return new LogMessage
            {
                ApplicationID = ApplicationID,
                GlobalID = "G-" + text,
                ServerID = "S1",
                RunningEnvironment = "D",
                ProjectID = "P",
                TransactionID = "T",
                ServiceID = "S",
                Message = text,
                Properties = "prop-" + text,
                CreatedAt = createdAt.ToString("yyyy-MM-dd HH:mm:ss.fff")
            };
        }

        private static void CreateDayDatabase(string path, int rows)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var connection = new SQLiteConnection($"Data Source={path};Version=3;Pooling=False;Journal Mode=Wal;");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE TransactLog (LogNo INTEGER PRIMARY KEY AUTOINCREMENT, Message TEXT);";
            command.ExecuteNonQuery();
            for (var i = 0; i < rows; i++)
            {
                command.CommandText = $"INSERT INTO TransactLog (Message) VALUES ('row-{i}');";
                command.ExecuteNonQuery();
            }
        }

        [Fact]
        public void LayoutAddsDateBeforeExtensionAndUsesWal()
        {
            var layout = SQLiteDailyLayout.Parse("URI=file:../sqlite/HDS/logger/transact.db;Journal Mode=Off;BinaryGUID=False;Version=3;")!;
            var date = new DateTime(2026, 12, 2);

            Assert.Equal("../sqlite/HDS/logger/transact_20261202.db", layout.PathFor(date));
            Assert.Equal("transact_", layout.FilePrefix);
            Assert.Equal("transact_20261202.zip", layout.ArchiveFileName(date));

            var connectionString = layout.ConnectionStringFor(date);
            Assert.Contains("URI=file:../sqlite/HDS/logger/transact_20261202.db", connectionString);
            Assert.Contains("Journal Mode=Wal", connectionString);
            Assert.DoesNotContain("Journal Mode=Off", connectionString);
            Assert.Contains("Synchronous=Full", connectionString);
            Assert.Contains("BinaryGUID=False", connectionString);
        }

        [Fact]
        public void LayoutSupportsDateTokenAndRejectsDateInDirectory()
        {
            var layout = SQLiteDailyLayout.Parse("URI=file:./log/tx-{yyyyMMdd}.sqlite;")!;
            Assert.Equal("./log/tx-20261202.sqlite", layout.PathFor(new DateTime(2026, 12, 2)));
            Assert.Null(SQLiteDailyLayout.Parse("URI=file:./{yyyyMMdd}/transact.db;"));
            Assert.Null(SQLiteDailyLayout.Parse("Data Source=transact.db;"));
        }

        [Fact]
        public void NormalizeCorrectsUnsafeRetentionValues()
        {
            var keepZero = DailySource(keepDays: 0, deleteAfterDays: 30);
            Assert.Equal(7, keepZero.SQLiteKeepDays);

            var tooShort = DailySource(keepDays: 7, deleteAfterDays: 5);
            Assert.Equal(8, tooShort.SQLiteDeleteAfterDays);

            var negative = DailySource(keepDays: 7, deleteAfterDays: -3);
            Assert.Equal(0, negative.SQLiteDeleteAfterDays);

            Assert.True(keepZero.IsDailyFileRotation());

            // SQLite 가 아니면 날짜별 파일 관리를 적용하지 않는다
            var notSqlite = new DataSource { ApplicationID = "X", DataProvider = "SqlServer", ConnectionString = "URI=file:x.db;" };
            SQLiteDailyFile.Normalize(notSqlite);
            Assert.False(notSqlite.IsDailyFileRotation());

            // SQLite 라도 file: 경로를 해석할 수 없으면 단일 파일로 동작한다
            var noFilePath = new DataSource { ApplicationID = "Y", DataProvider = "SQLite", ConnectionString = "Data Source=x.db;Version=3;" };
            SQLiteDailyFile.Normalize(noFilePath);
            Assert.False(noFilePath.IsDailyFileRotation());
        }

        [Fact]
        public void ArchiveTimeMustBeHourMinuteOrFallsBackToDefault()
        {
            Assert.Equal("00:10", DailySource().SQLiteArchiveTime);

            var custom = DailySource();
            custom.SQLiteArchiveTime = "03:30";
            SQLiteDailyFile.Normalize(custom);
            Assert.Equal("03:30", custom.SQLiteArchiveTime);

            foreach (var invalid in new[] { "", "25:00", "3:30pm", "abc" })
            {
                var dataSource = DailySource();
                dataSource.SQLiteArchiveTime = invalid;
                SQLiteDailyFile.Normalize(dataSource);
                Assert.Equal("00:10", dataSource.SQLiteArchiveTime);
            }
        }

        [Fact]
        public async Task InsertCreatesDailyFilesAndListMergesAcrossDays()
        {
            var dataSource = DailySource();
            var client = CreateClient(dataSource);
            var today = DateTime.Now.Date;

            Assert.True(await client.InsertWithPolicy(Message(today.AddHours(1), "today-a")));
            Assert.True(await client.InsertWithPolicy(Message(today.AddHours(2), "today-b")));
            Assert.True(await client.InsertWithPolicy(Message(today.AddDays(-1).AddHours(3), "yesterday")));
            Assert.True(await client.InsertWithPolicy(Message(today.AddDays(-3).AddHours(4), "three-days-ago")));

            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)!;
            Assert.Equal(3, layout.ListFiles().Count);
            Assert.True(File.Exists(layout.PathFor(today)));
            Assert.True(File.Exists(layout.PathFor(today.AddDays(-1))));
            Assert.True(File.Exists(layout.PathFor(today.AddDays(-3))));
            Assert.False(File.Exists(layout.PathFor(today.AddDays(-2))));

            using var list = await client.LogList(ApplicationID, null, null, null, null, null, null,
                today.AddDays(-5).ToString("yyyy-MM-dd 00:00:00"), today.ToString("yyyy-MM-dd 23:59:59"));
            Assert.NotNull(list);
            var table = list!.Tables[0];
            Assert.Equal(4, table.Rows.Count);
            Assert.True(table.Columns.Contains("LogDate"));
            Assert.True(table.Columns.Contains("LogNo"));

            // 최신 날짜부터, 같은 날짜 안에서는 LogNo 내림차순
            Assert.Equal(
                [today.ToString("yyyy-MM-dd"), today.ToString("yyyy-MM-dd"), today.AddDays(-1).ToString("yyyy-MM-dd"), today.AddDays(-3).ToString("yyyy-MM-dd")],
                table.Rows.Cast<DataRow>().Select(row => (string)row["LogDate"]).ToArray());
            Assert.Equal(2L, Convert.ToInt64(table.Rows[0]["LogNo"]));
            Assert.Equal(1L, Convert.ToInt64(table.Rows[1]["LogNo"]));

            // 목록 범위를 좁히면 해당 날짜 파일만 조회
            using var yesterdayOnly = await client.LogList(ApplicationID, null, null, null, null, null, null,
                today.AddDays(-1).ToString("yyyy-MM-dd 00:00:00"), today.AddDays(-1).ToString("yyyy-MM-dd 23:59:59"));
            Assert.Single(yesterdayOnly!.Tables[0].Rows);
        }

        [Fact]
        public async Task ListDoesNotCreateMissingDayFiles()
        {
            var dataSource = DailySource();
            var client = CreateClient(dataSource);
            var today = DateTime.Now.Date;

            using var list = await client.LogList(ApplicationID, null, null, null, null, null, null,
                today.AddDays(-5).ToString("yyyy-MM-dd 00:00:00"), today.ToString("yyyy-MM-dd 23:59:59"));

            Assert.Null(list);
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)!;
            Assert.Empty(layout.ListFiles());
        }

        [Fact]
        public async Task DetailUsesLogDateBecauseLogNoRestartsEveryDay()
        {
            var dataSource = DailySource();
            var client = CreateClient(dataSource);
            var today = DateTime.Now.Date;

            await client.InsertWithPolicy(Message(today.AddHours(1), "today"));
            await client.InsertWithPolicy(Message(today.AddDays(-1).AddHours(1), "yesterday"));

            using var byDate = await client.LogDetail(ApplicationID, "1", today.AddDays(-1).ToString("yyyy-MM-dd"));
            Assert.Equal("yesterday", (string)byDate!.Tables[0].Rows[0]["Message"]);

            // 날짜를 생략하면 최신 날짜 파일부터 찾는다
            using var latest = await client.LogDetail(ApplicationID, "1");
            Assert.Equal("today", (string)latest!.Tables[0].Rows[0]["Message"]);

            using var missing = await client.LogDetail(ApplicationID, "99", today.ToString("yyyy-MM-dd"));
            Assert.Null(missing);
        }

        [Fact]
        public async Task InsertOutsideKeepWindowIsSkippedWithoutCreatingFile()
        {
            var dataSource = DailySource(keepDays: 7);
            var client = CreateClient(dataSource);
            var today = DateTime.Now.Date;

            Assert.False(await client.InsertWithPolicy(Message(today.AddDays(-7).AddHours(1), "too-old")));

            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)!;
            Assert.Empty(layout.ListFiles());

            // 보관 범위의 첫 날(오늘 포함 7일)은 저장
            Assert.True(await client.InsertWithPolicy(Message(today.AddDays(-6).AddHours(1), "edge")));
            Assert.Single(layout.ListFiles());

            // 서킷브레이커는 열리지 않아 이후 로그도 저장
            Assert.True(await client.InsertWithPolicy(Message(today.AddHours(1), "after")));
        }

        [Fact]
        public async Task ConcurrentFirstInsertsOfNewDayAreSafe()
        {
            var dataSource = DailySource();
            var client = CreateClient(dataSource);
            var today = DateTime.Now.Date;

            var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => client.InsertWithPolicy(Message(today.AddSeconds(i), "c" + i))));
            Assert.All(results, Assert.True);

            using var list = await client.LogList(ApplicationID, null, null, null, null, null, null,
                today.ToString("yyyy-MM-dd 00:00:00"), today.ToString("yyyy-MM-dd 23:59:59"));
            Assert.Equal(20, list!.Tables[0].Rows.Count);
        }

        [Fact]
        public void ArchiveCompressesOldDaysVerifiesAndDeletesOriginals()
        {
            var dataSource = DailySource(keepDays: 7, deleteAfterDays: 30);
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)!;
            var now = new DateTime(2026, 12, 10, 0, 10, 0);

            // 보관 시작일 = 12/4. 12/1, 12/3 은 압축 대상, 12/4, 12/10 은 유지
            foreach (var day in new[] { 1, 3, 4, 10 })
            {
                CreateDayDatabase(layout.PathFor(new DateTime(2026, 12, day)), 5);
            }

            var result = SQLiteDailyArchiver.Run(dataSource, now, CancellationToken.None);

            Assert.Equal(2, result.Archived);
            Assert.Equal(0, result.Failed);
            Assert.False(File.Exists(layout.PathFor(new DateTime(2026, 12, 1))));
            Assert.False(File.Exists(layout.PathFor(new DateTime(2026, 12, 3))));
            Assert.True(File.Exists(layout.PathFor(new DateTime(2026, 12, 4))));
            Assert.True(File.Exists(layout.PathFor(new DateTime(2026, 12, 10))));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(layout.PathFor(now))!, "*-wal"));

            var zipPath = Path.Combine(SQLiteDailyArchiver.ArchiveDirectory(layout), "transact_20261201.zip");
            Assert.True(File.Exists(zipPath));
            Assert.Empty(Directory.GetFiles(SQLiteDailyArchiver.ArchiveDirectory(layout), "*.tmp"));

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                Assert.NotNull(archive.GetEntry("transact_20261201.db"));
                Assert.NotNull(archive.GetEntry("manifest.json"));
            }

            // 압축본에서 꺼낸 DB 에 원본 행이 그대로 있어야 한다
            var restored = Path.Combine(root, "restored");
            ZipFile.ExtractToDirectory(zipPath, restored);
            using (var connection = new SQLiteConnection($"Data Source={Path.Combine(restored, "transact_20261201.db")};Version=3;Pooling=False;"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM TransactLog;";
                Assert.Equal(5L, Convert.ToInt64(command.ExecuteScalar()));
            }

            // 다시 실행해도 변화 없음
            var second = SQLiteDailyArchiver.Run(dataSource, now, CancellationToken.None);
            Assert.Equal(0, second.Archived);
            Assert.Equal(0, second.Failed);
        }

        [Fact]
        public void ArchiveDeletesZipsOlderThanDeleteAfterDaysByLogDate()
        {
            var dataSource = DailySource(keepDays: 7, deleteAfterDays: 30);
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)!;
            var now = new DateTime(2026, 12, 31, 0, 10, 0);
            var archiveDirectory = SQLiteDailyArchiver.ArchiveDirectory(layout);
            Directory.CreateDirectory(archiveDirectory);

            // 기준일 = 12/1. 11/30 은 삭제, 12/1 은 유지
            File.WriteAllText(Path.Combine(archiveDirectory, "transact_20261130.zip"), "x");
            File.WriteAllText(Path.Combine(archiveDirectory, "transact_20261201.zip"), "x");
            File.WriteAllText(Path.Combine(archiveDirectory, "transact_20261220.zip"), "x");
            File.WriteAllText(Path.Combine(archiveDirectory, "other.zip"), "x");

            var result = SQLiteDailyArchiver.Run(dataSource, now, CancellationToken.None);

            Assert.Equal(1, result.DeletedArchives);
            Assert.False(File.Exists(Path.Combine(archiveDirectory, "transact_20261130.zip")));
            Assert.True(File.Exists(Path.Combine(archiveDirectory, "transact_20261201.zip")));
            Assert.True(File.Exists(Path.Combine(archiveDirectory, "transact_20261220.zip")));
            Assert.True(File.Exists(Path.Combine(archiveDirectory, "other.zip")));
        }

        [Fact]
        public void ArchiveNeverDeletesWhenDeleteAfterDaysIsZero()
        {
            var dataSource = DailySource(keepDays: 7, deleteAfterDays: 0);
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)!;
            var archiveDirectory = SQLiteDailyArchiver.ArchiveDirectory(layout);
            Directory.CreateDirectory(archiveDirectory);
            File.WriteAllText(Path.Combine(archiveDirectory, "transact_20200101.zip"), "x");

            var result = SQLiteDailyArchiver.Run(dataSource, new DateTime(2026, 12, 31), CancellationToken.None);

            Assert.Equal(0, result.DeletedArchives);
            Assert.True(File.Exists(Path.Combine(archiveDirectory, "transact_20200101.zip")));
        }

        [Fact]
        public void ArchiveKeepsOriginalWhenExistingZipDoesNotMatch()
        {
            var dataSource = DailySource();
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)!;
            var now = new DateTime(2026, 12, 10, 0, 10, 0);
            var databasePath = layout.PathFor(new DateTime(2026, 12, 1));
            CreateDayDatabase(databasePath, 3);

            var archiveDirectory = SQLiteDailyArchiver.ArchiveDirectory(layout);
            Directory.CreateDirectory(archiveDirectory);
            var zipPath = Path.Combine(archiveDirectory, "transact_20261201.zip");
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("transact_20261201.db");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("different content");
            }

            var result = SQLiteDailyArchiver.Run(dataSource, now, CancellationToken.None);

            Assert.Equal(0, result.Archived);
            Assert.Equal(1, result.Failed);
            Assert.True(File.Exists(databasePath));
        }

        [Fact]
        public void ArchiveStopsAtFailedDayAndKeepsLaterOriginals()
        {
            var dataSource = DailySource();
            var layout = SQLiteDailyLayout.Parse(dataSource.ConnectionString)!;
            var now = new DateTime(2026, 12, 10, 0, 10, 0);
            var brokenPath = layout.PathFor(new DateTime(2026, 12, 1));
            var healthyPath = layout.PathFor(new DateTime(2026, 12, 2));

            Directory.CreateDirectory(Path.GetDirectoryName(brokenPath)!);
            File.WriteAllText(brokenPath, "this is not a sqlite database");
            CreateDayDatabase(healthyPath, 2);

            var result = SQLiteDailyArchiver.Run(dataSource, now, CancellationToken.None);

            Assert.Equal(0, result.Archived);
            Assert.Equal(1, result.Failed);
            Assert.True(File.Exists(brokenPath));
            Assert.True(File.Exists(healthyPath));
        }
    }
}
