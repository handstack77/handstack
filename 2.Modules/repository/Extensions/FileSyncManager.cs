using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;

using Serilog;

namespace repository.Extensions
{
    public delegate void ChangedFile(WatcherChangeTypes watcherChangeTypes, FileInfo fileInfo);

    public class FileSyncManager : IDisposable
    {
        public event ChangedFile? MonitoringFile;

        private const char QueueDelimiter = '|';

        private bool isDesposed;
        private readonly CancellationTokenSource processCancellation = new();
        private readonly FileSystemWatcher fileSystemWatcher;
        private readonly ConcurrentQueue<string> queue = new();
        private readonly ConcurrentDictionary<string, DateTime> lastEventTimes = new();

        public FileSyncManager(string sourceRootDirectory, string filter)
        {
            fileSystemWatcher = new FileSystemWatcher(sourceRootDirectory);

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
                    if (File.Exists(e.FullPath) == true)
                    {
                        EnqueueChange(WatcherChangeTypes.Created, e.FullPath);
                    }
                };
                fileSystemWatcher.Error += HandleError;

                Task.Run(() => ProcessQueue(processCancellation.Token));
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
            if (Enum.TryParse(watcherText, out watcherChangeTypes) == false)
            {
                return false;
            }

            filePath = watchFilePath.SubstringSafe(delimiterIndex + 1);
            return !string.IsNullOrWhiteSpace(filePath);
        }

        private async Task ProcessQueue(CancellationToken cancellationToken)
        {
            while (cancellationToken.IsCancellationRequested == false)
            {
                if (queue.TryDequeue(out var watchFilePath) == true)
                {
                    if (!string.IsNullOrWhiteSpace(watchFilePath) && TryParseQueueItem(watchFilePath, out var watcherChangeTypes, out var filePath))
                    {
                        if (watcherChangeTypes == WatcherChangeTypes.Deleted)
                        {
                            MonitoringFile?.Invoke(watcherChangeTypes, new FileInfo(filePath));
                        }
                        else if ((watcherChangeTypes == WatcherChangeTypes.Created || watcherChangeTypes == WatcherChangeTypes.Changed) && File.Exists(filePath) == true)
                        {
                            MonitoringFile?.Invoke(watcherChangeTypes, new FileInfo(filePath));
                        }

                        await DelayUnlessCancelled(200, cancellationToken);

                        lastEventTimes.TryRemove(watchFilePath, out _);
                    }
                }
                else
                {
                    await DelayUnlessCancelled(1000, cancellationToken);
                }
            }
        }

        private static async Task DelayUnlessCancelled(int milliseconds, CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(milliseconds, cancellationToken);
            }
            catch (OperationCanceledException)
            {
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
            Log.Error(e.GetException(), e.ToStringSafe());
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
                processCancellation.Cancel();
                processCancellation.Dispose();
            }

            isDesposed = true;
        }
    }
}


