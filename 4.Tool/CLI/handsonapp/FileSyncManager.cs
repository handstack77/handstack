using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;

namespace handsonapp
{
    public delegate Task ChangedFile(WatcherChangeTypes watcherChangeTypes, FileInfo fileInfo);

    public class FileSyncManager : IDisposable
    {
        public event ChangedFile? MonitoringFile;

        private bool isDesposed;
        private readonly FileSystemWatcher fileSystemWatcher;
        private readonly ConcurrentQueue<string> queue = new();
        private readonly ConcurrentDictionary<string, DateTime> lastEventTimes = new();

        public FileSyncManager(string sourceRootDirectory, string filter)
        {
            fileSystemWatcher = new FileSystemWatcher(sourceRootDirectory);

            if (string.IsNullOrWhiteSpace(filter) == false)
            {
                fileSystemWatcher.InternalBufferSize = 65536;
                if (filter.IndexOf('|') > -1)
                {
                    foreach (var item in filter.Split("|"))
                    {
                        if (string.IsNullOrWhiteSpace(item.Trim()) == false)
                        {
                            fileSystemWatcher.Filters.Add(item.Trim());
                        }
                    }
                }
                else
                {
                    fileSystemWatcher.Filter = filter;
                }
                fileSystemWatcher.IncludeSubdirectories = true;
                fileSystemWatcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size;

                fileSystemWatcher.Created += (s, e) => queue.Enqueue("Created|" + e.FullPath);
                fileSystemWatcher.Deleted += (s, e) => queue.Enqueue("Deleted|" + e.FullPath);
                fileSystemWatcher.Changed += (s, e) =>
                {
                    var key = "Changed|" + e.FullPath;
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
                    queue.Enqueue("Deleted|" + e.OldFullPath);
                    if (File.Exists(e.FullPath) == true)
                    {
                        queue.Enqueue("Created|" + e.FullPath);
                    }
                };
                fileSystemWatcher.Error += HandleError;

                Task.Run(ProcessQueue);
            }
        }

        private async Task ProcessQueue()
        {
            while (true)
            {
                if (queue.TryDequeue(out var watchFilePath) == true)
                {
                    if (string.IsNullOrWhiteSpace(watchFilePath) == false)
                    {
                        var watcherChangeTypes = Enum.Parse<WatcherChangeTypes>(watchFilePath.Split("|")[0]);
                        var filePath = watchFilePath.Split("|")[1];

                        if (watcherChangeTypes == WatcherChangeTypes.Deleted)
                        {
                            await InvokeMonitoringFileAsync(watcherChangeTypes, filePath);
                        }
                        else if ((watcherChangeTypes == WatcherChangeTypes.Created || watcherChangeTypes == WatcherChangeTypes.Changed) && File.Exists(filePath) == true)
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
                    Console.WriteLine($"변경 처리 예외. 변경 유형: {watcherChangeTypes}, 파일: {filePath}, 메시지: {exception.Message}");
                }
            }
        }

        public void Start()
        {
            fileSystemWatcher.EnableRaisingEvents = true;
        }

        public void Stop()
        {
            fileSystemWatcher.EnableRaisingEvents = false;
        }

        private void HandleError(object sender, ErrorEventArgs e)
        {
            Console.WriteLine($"{e.GetException()}, {e}");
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
            if (isDesposed == true)
            {
                return;
            }

            if (disposing)
            {
                fileSystemWatcher.Dispose();
            }

            isDesposed = true;
        }
    }
}
