using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using HandStack.Core.ExtensionMethod;

namespace forbes.Extensions
{
    public delegate Task ChangedFile(WatcherChangeTypes watcherChangeTypes, FileInfo fileInfo);

    public class FileSyncManager : IDisposable
    {
        public event ChangedFile? MonitoringFile;

        private const char QueueDelimiter = '|';

        private readonly bool isSyncEnabled = true;
        private bool isDisposed;
        private readonly FileSystemWatcher fileSystemWatcher;
        private readonly ConcurrentQueue<string> queue = new();
        private readonly ConcurrentDictionary<string, DateTime> lastEventTimes = new();

        public FileSyncManager(string sourceRootDirectory, string filter)
            : this(sourceRootDirectory, filter, null)
        {
        }

        public FileSyncManager(string sourceRootDirectory, string filter, string? fileSyncAccessToken)
        {
            fileSystemWatcher = new FileSystemWatcher(sourceRootDirectory);
            if (fileSyncAccessToken != null && string.IsNullOrWhiteSpace(fileSyncAccessToken))
            {
                TraceLogger.Error("FileSync 동기화를 건너뜁니다. FileSyncAccessToken 값이 비어 있습니다.");
                isSyncEnabled = false;
                return;
            }

            if (!string.IsNullOrWhiteSpace(filter))
            {
                fileSystemWatcher.InternalBufferSize = 65536;
                ConfigureFilters(filter);

                fileSystemWatcher.IncludeSubdirectories = true;
                fileSystemWatcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size;

                fileSystemWatcher.Created += (s, e) => EnqueueChange(WatcherChangeTypes.Created, e.FullPath);
                fileSystemWatcher.Deleted += (s, e) => EnqueueChange(WatcherChangeTypes.Deleted, e.FullPath);
                fileSystemWatcher.Changed += (s, e) =>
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

                fileSystemWatcher.Renamed += (s, e) =>
                {
                    EnqueueChange(WatcherChangeTypes.Deleted, e.OldFullPath);
                    if (File.Exists(e.FullPath))
                    {
                        EnqueueChange(WatcherChangeTypes.Created, e.FullPath);
                    }
                };
                fileSystemWatcher.Error += (s, e) => Console.Error.WriteLine(e.GetException().ToString());

                Task.Run(ProcessQueue);
            }
        }

        private void ConfigureFilters(string filter)
        {
            if (filter.IndexOf(QueueDelimiter) > -1)
            {
                var filters = filter.Split(QueueDelimiter);
                foreach (var item in filters)
                {
                    var trimItem = item.Trim();
                    if (!string.IsNullOrWhiteSpace(trimItem))
                    {
                        fileSystemWatcher.Filters.Add(trimItem);
                    }
                }

                return;
            }

            fileSystemWatcher.Filter = filter;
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

            fileSystemWatcher.EnableRaisingEvents = true;
        }

        public void Stop()
        {
            fileSystemWatcher.EnableRaisingEvents = false;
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

            if (disposing)
            {
                fileSystemWatcher.Dispose();
            }

            isDisposed = true;
        }
    }
}

