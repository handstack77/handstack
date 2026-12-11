using System;

using Serilog;

namespace handstack
{
    internal static class CommandExit
    {
        public const int Success = 0;
        public const int Failure = 1;

        public static int Run(string commandName, Func<int> action)
        {
            try
            {
                return action();
            }
            catch (Exception exception)
            {
                Log.Error(exception, $"{commandName} 오류");
                return Failure;
            }
        }
    }
}
