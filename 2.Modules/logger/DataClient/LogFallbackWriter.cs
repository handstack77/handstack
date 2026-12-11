using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using HandStack.Web;
using HandStack.Web.MessageContract.Message;

using logger.Entity;

using Newtonsoft.Json;

using Serilog;

namespace logger.DataClient
{
    public static class LogFallbackWriter
    {
        private static readonly object writeLock = new();

        public static bool Write(LogMessage request, IReadOnlyDictionary<string, object?>? extraPayload, string reason)
        {
            try
            {
                var directoryPath = GlobalConfiguration.GetBaseDirectoryPath(ModuleConfiguration.FallbackLogPath);
                var applicationID = string.Concat((request.ApplicationID ?? "").Split(Path.GetInvalidFileNameChars()));
                var filePath = Path.Combine(directoryPath, $"{(string.IsNullOrWhiteSpace(applicationID) ? "unknown" : applicationID)}-{DateTime.Now:yyyyMMdd}.jsonl");
                var line = JsonConvert.SerializeObject(new
                {
                    FallbackAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                    Reason = reason,
                    Log = request,
                    ExtraPayload = extraPayload
                });

                lock (writeLock)
                {
                    File.AppendAllText(filePath, line + Environment.NewLine, new UTF8Encoding(false));
                }

                return true;
            }
            catch (Exception exception)
            {
                Log.Logger.Error(exception, "[{LogCategory}] 대체 로그 파일 기록 실패", "LogFallbackWriter/Write");
                return false;
            }
        }
    }
}
