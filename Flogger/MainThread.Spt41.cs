using System.Threading.Tasks;

namespace Flogger
{
    // On SPT 4.1 an await comes back on the main thread by itself, and the game's tasks are plain ones.
    internal static class MainThread
    {
        public static Task<T> Await<T>(Task<T> task)
        {
            return task;
        }
    }
}
