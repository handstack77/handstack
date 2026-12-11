using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using HandStack.Core.ExtensionMethod;

namespace forbes.Extensions
{
    public delegate Task ChangedFile(WatcherChangeTypes watcherChangeTypes, FileInfo fileInfo);

    public class FileSyncManager : IDisposable
    {
        public event ChangedFile? MonitoringFile;

        private const char QueueDelimiter = '|';

        private const int MaxWatcherRecoveryAttempts = 60;

        private readonly bool isSyncEnabled = true;
        private bool isDisposed;
        private bool isStarted;
        private int isRecovering;
        private readonly object watcherLock = new();
        private readonly string sourceRootDirectory;
        private readonly string filter;
        private FileSystemWatcher fileSystemWatcher;
        private readonly ConcurrentQueue<string> queue = new();
        private readonly ConcurrentDictionary<string, DateTime> lastEventTimes = new();

        public FileSyncManager(string sourceRootDirectory, string filter)
            : this(sourceRootDirectory, filter, null)
        {
        }

        public FileSyncManager(string sourceRootDirectory, string filter, string? fileSyncAccessToken)
        {
            this.sourceRootDirectory = sourceRootDirectory;
            this.filter = filter;
            fileSystemWatcher = new FileSystemWatcher(sourceRootDirectory);
            if (fileSyncAccessToken != null && string.IsNullOrWhiteSpace(fileSyncAccessToken))
            {
                TraceLogger.Error("FileSync 동기화를 건너뜁니다. FileSyncAccessToken 값이 비어 있습니다.");
                isSyncEnabled = false;
                return;
            }

            if (!string.IsNullOrWhiteSpace(filter))
            {
                ConfigureWatcher(fileSystemWatcher);

                Task.Run(ProcessQueue);
            }
        }

        private void ConfigureWatcher(FileSystemWatcher watcher)
        {
            watcher.InternalBufferSize = 65536;
            ConfigureFilters(watcher, filter);

            watcher.IncludeSubdirectories = true;
            watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite;

            watcher.Created += (s, e) => EnqueueChange(WatcherChangeTypes.Created, e.FullPath);
            watcher.Deleted += (s, e) => EnqueueChange(WatcherChangeTypes.Deleted, e.FullPath);
            watcher.Changed += (s, e) =>
            {
                var key = $"{WatcherChangeTypes.Changed}{QueueDelimiter}{e.FullPath}";
                var now = DateTime.Now;

                if (lastEventTimes.TryGetValue(key, out var lastEventTime) && (now - lastEventTime).TotalMilliseconds < 100)
                {
                    return;
                }

                lastEventTimes[key] = now;
                queue.Enqueue(key);
            };

            watcher.Renamed += (s, e) =>
            {
                EnqueueChange(WatcherChangeTypes.Deleted, e.OldFullPath);
                if (File.Exists(e.FullPath))
                {
                    EnqueueChange(WatcherChangeTypes.Created, e.FullPath);
                }
            };
            watcher.Error += (s, e) =>
            {
                TraceLogger.Error($"FileSync 감시 오류로 감시기를 다시 만듭니다. 경로: {sourceRootDirectory}, 메시지: {e.GetException().Message}");
                _ = RecoverWatcherAsync();
            };
        }

        private async Task RecoverWatcherAsync()
        {
            if (Interlocked.Exchange(ref isRecovering, 1) == 1)
            {
                return;
            }

            try
            {
                for (var attempt = 1; attempt <= MaxWatcherRecoveryAttempts; attempt++)
                {
                    await Task.Delay(Math.Min(attempt, 10) * 1000);

                    lock (watcherLock)
                    {
                        if (isDisposed)
                        {
                            return;
                        }

                        try
                        {
                            var recoveredWatcher = new FileSystemWatcher(sourceRootDirectory);
                            ConfigureWatcher(recoveredWatcher);

                            var previousWatcher = fileSystemWatcher;
                            fileSystemWatcher = recoveredWatcher;
                            previousWatcher.Dispose();

                            if (isStarted)
                            {
                                recoveredWatcher.EnableRaisingEvents = true;
                            }

                            TraceLogger.Info($"FileSync 감시기를 다시 시작했습니다. 경로: {sourceRootDirectory}, 시도: {attempt}");
                            return;
                        }
                        catch (Exception exception)
                        {
                            TraceLogger.Error($"FileSync 감시기 재시작 실패. 경로: {sourceRootDirectory}, 시도: {attempt}, 메시지: {exception.Message}");
                        }
                    }
                }

                TraceLogger.Error($"FileSync 감시기 재시작을 {MaxWatcherRecoveryAttempts}회 시도했지만 실패해 감시를 중단합니다. 경로: {sourceRootDirectory}");
            }
            finally
            {
                Interlocked.Exchange(ref isRecovering, 0);
            }
        }

        private static void ConfigureFilters(FileSystemWatcher watcher, string filter)
        {
            if (filter.IndexOf(QueueDelimiter) > -1)
            {
                var filters = filter.Split(QueueDelimiter);
                foreach (var item in filters)
                {
                    var trimItem = item.Trim();
                    if (!string.IsNullOrWhiteSpace(trimItem))
                    {
                        watcher.Filters.Add(trimItem);
                    }
                }

                return;
            }

            watcher.Filter = filter;
        }

        private void EnqueueChange(WatcherChangeTypes watcherChangeTypes, string fullPath)
        {
            queue.Enqueue($"{watcherChangeTypes}{QueueDelimiter}{fullPath}");
        }

        private static bool TryParseQueueItem(string watchFilePath, out WatcherChangeTypes watcherChangeTypes, out string filePath)
        {
            watcherChangeTypes = default;
            filePath = string.Empty;

            var delimiterIndex = watchFilePath.IndexOf(QueueDelimiter);
            if (delimiterIndex <= 0 || delimiterIndex >= watchFilePath.Length - 1)
            {
                return false;
            }

            var watcherText = watchFilePath.SubstringSafe(0, delimiterIndex);
            if (!Enum.TryParse(watcherText, out watcherChangeTypes))
            {
                return false;
            }

            filePath = watchFilePath.SubstringSafe(delimiterIndex + 1);
            return !string.IsNullOrWhiteSpace(filePath);
        }

        private async Task ProcessQueue()
        {
            while (true)
            {
                if (queue.TryDequeue(out var watchFilePath))
                {
                    if (!string.IsNullOrWhiteSpace(watchFilePath) && TryParseQueueItem(watchFilePath, out var watcherChangeTypes, out var filePath))
                    {
                        if (watcherChangeTypes == WatcherChangeTypes.Deleted)
                        {
                            await InvokeMonitoringFileAsync(watcherChangeTypes, filePath);
                        }
                        else if ((watcherChangeTypes == WatcherChangeTypes.Created || watcherChangeTypes == WatcherChangeTypes.Changed) && File.Exists(filePath))
                        {
                            await InvokeMonitoringFileAsync(watcherChangeTypes, filePath);
                        }

                        await Task.Delay(200);
                        lastEventTimes.TryRemove(watchFilePath, out _);
                    }
                }
                else
                {
                    await Task.Delay(1000);
                }
            }
        }

        private async Task InvokeMonitoringFileAsync(WatcherChangeTypes watcherChangeTypes, string filePath)
        {
            var handlers = MonitoringFile?.GetInvocationList();
            if (handlers is null)
            {
                return;
            }

            foreach (ChangedFile handler in handlers)
            {
                try
                {
                    await handler(watcherChangeTypes, new FileInfo(filePath));
                }
                catch (Exception exception)
                {
                    TraceLogger.Error($"FileSync 변경 처리 예외. 변경 유형: {watcherChangeTypes}, 파일: {filePath}, 메시지: {exception.Message}");
                }
            }
        }

        public void Start()
        {
            if (!isSyncEnabled)
            {
                return;
            }

            lock (watcherLock)
            {
                isStarted = true;
                fileSystemWatcher.EnableRaisingEvents = true;
            }
        }

        public void Stop()
        {
            lock (watcherLock)
            {
                isStarted = false;
                fileSystemWatcher.EnableRaisingEvents = false;
            }
        }

        ~FileSyncManager()
        {
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        public virtual void Dispose(bool disposing)
        {
            if (isDisposed)
            {
                return;
            }

            lock (watcherLock)
            {
                isDisposed = true;
                if (disposing)
                {
                    fileSystemWatcher.Dispose();
                }
            }
        }
    }
}

