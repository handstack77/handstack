using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using logger.DataClient;
using logger.Entity;

using Microsoft.Extensions.Hosting;

using Serilog;

namespace logger.Services
{
    /// <summary>
    /// SQLite 데이터 소스의 날짜별 파일을 데이터 소스마다 지정한 시각(SQLiteArchiveTime, 기본 00:10)에 압축하고
    /// 보관 기간이 지난 압축본을 삭제합니다. 모듈이 늦게 시작되면 그 시각이 지난 뒤 밀린 날짜를 바로 처리합니다.
    /// </summary>
    internal class SQLiteArchiveService(ILogger logger) : BackgroundService
    {
        private static readonly TimeSpan DefaultArchiveTime = new(0, 10, 0);
        private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(10);

        private readonly ILogger logger = logger;

        private sealed class ArchiveState
        {
            public DateTime? CompletedDate;
            public DateTime NextAttempt = DateTime.MinValue;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                var dataSources = ModuleConfiguration.DataSource.Where(item => item.IsDailyFileRotation()).ToList();
                if (dataSources.Count == 0)
                {
                    return;
                }

                var states = new Dictionary<string, ArchiveState>(StringComparer.Ordinal);
                foreach (var dataSource in dataSources)
                {
                    states[dataSource.ApplicationID] = new ArchiveState();
                    var archiveTime = ResolveArchiveTime(dataSource).ToString(@"hh\:mm");
                    logger.Information("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} SQLite 날짜별 파일 압축·정리 서비스 시작. 실행 시각 {archiveTime}", "SQLiteArchiveService/ExecuteAsync");
                }

                await Task.Delay(StartDelay, stoppingToken);

                while (stoppingToken.IsCancellationRequested == false)
                {
                    var now = DateTime.Now;
                    foreach (var dataSource in dataSources)
                    {
                        var state = states[dataSource.ApplicationID];
                        if (state.CompletedDate == now.Date || now.TimeOfDay < ResolveArchiveTime(dataSource) || now < state.NextAttempt)
                        {
                            continue;
                        }

                        var succeeded = await Task.Run(() => RunOnce(dataSource, now, stoppingToken), stoppingToken);
                        if (succeeded == true)
                        {
                            state.CompletedDate = now.Date;
                        }
                        else
                        {
                            state.NextAttempt = DateTime.Now.Add(RetryInterval);
                        }
                    }

                    await Task.Delay(CheckInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                logger.Error(exception, "[{LogCategory}] SQLite 날짜별 파일 압축·정리 서비스 오류", "SQLiteArchiveService/ExecuteAsync");
            }
        }

        private bool RunOnce(DataSource dataSource, DateTime now, CancellationToken cancellationToken)
        {
            try
            {
                var result = SQLiteDailyArchiver.Run(dataSource, now, cancellationToken);
                if (result.Archived > 0 || result.DeletedArchives > 0)
                {
                    logger.Information("[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} 압축 {result.Archived}건, 만료 압축본 삭제 {result.DeletedArchives}건", "SQLiteArchiveService/RunOnce");
                }

                return result.Failed == 0;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.Error(exception, "[{LogCategory}] " + $"ApplicationID: {dataSource.ApplicationID} SQLite 압축·정리 오류", "SQLiteArchiveService/RunOnce");
                return false;
            }
        }

        private static TimeSpan ResolveArchiveTime(DataSource dataSource)
        {
            return SQLiteDailyFile.TryParseArchiveTime(dataSource.SQLiteArchiveTime, out var value) == true ? value : DefaultArchiveTime;
        }
    }
}
