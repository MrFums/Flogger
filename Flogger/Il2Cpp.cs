using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes;

namespace Flogger
{
    // SPT 5.0's game is IL2CPP: its objects come wrapped, and a new wrapper can be made for the same object at any time,
    // so objects are told apart by their pointer, never by reference.
    internal static class Il2Cpp
    {
        public static IEnumerable<T> Items<T>(Il2CppSystem.Collections.Generic.IEnumerable<T> source) where T : Il2CppObjectBase
        {
            if (source == null)
                yield break;

            var enumerator = source.GetEnumerator();
            var plain = enumerator.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (plain.MoveNext())
                yield return enumerator.Current;
        }

        public static bool Same(Il2CppObjectBase a, Il2CppObjectBase b)
        {
            if (a == null || b == null)
                return a == null && b == null;
            return a.Pointer == b.Pointer;
        }

        public static IntPtr Key(Il2CppObjectBase obj)
        {
            return obj == null ? IntPtr.Zero : obj.Pointer;
        }

        public static bool Is<T>(Il2CppObjectBase obj) where T : Il2CppObjectBase
        {
            return obj != null && obj.TryCast<T>() != null;
        }
    }

    // On SPT 5.0 the main thread has no SynchronizationContext for plugin code, so an await would come back on a worker
    // thread, where Unity and game calls aren't safe. This one is installed and pumped from the Runner every frame.
    internal sealed class MainThreadContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback, object)> _queue = new ConcurrentQueue<(SendOrPostCallback, object)>();
        private readonly int _thread = Environment.CurrentManagedThreadId;

        public override void Post(SendOrPostCallback d, object state)
        {
            _queue.Enqueue((d, state));
        }

        public override void Send(SendOrPostCallback d, object state)
        {
            if (Environment.CurrentManagedThreadId == _thread)
            {
                d(state);
                return;
            }

            using (var done = new ManualResetEventSlim())
            {
                Exception error = null;
                Post(_ =>
                {
                    try
                    {
                        d(state);
                    }
                    catch (Exception e)
                    {
                        error = e;
                    }
                    finally
                    {
                        done.Set();
                    }
                }, null);
                done.Wait();
                if (error != null)
                    throw new AggregateException(error);
            }
        }

        public override SynchronizationContext CreateCopy()
        {
            return this;
        }

        public void Pump()
        {
            int count = _queue.Count;
            while (count-- > 0 && _queue.TryDequeue(out var item))
            {
                try
                {
                    item.Item1(item.Item2);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogError(e);
                }
            }
        }
    }

    internal static class MainThread
    {
        private static MainThreadContext _context;
        private static readonly List<Action> Polls = new List<Action>();

        public static void Pump()
        {
            if (_context == null)
                _context = new MainThreadContext();
            if (SynchronizationContext.Current != _context)
                SynchronizationContext.SetSynchronizationContext(_context);

            for (int i = Polls.Count - 1; i >= 0; i--)
            {
                Action poll = Polls[i];
                Polls.RemoveAt(i);
                poll();
            }

            _context.Pump();
        }

        // A game Task finishes on the game's side; it's checked once a frame and handed over as a managed one.
        public static Task<T> Await<T>(Il2CppSystem.Threading.Tasks.Task<T> task)
        {
            if (task == null)
                return Task.FromException<T>(new InvalidOperationException("the game returned no task"));

            var source = new TaskCompletionSource<T>();

            void Poll()
            {
                try
                {
                    if (!task.IsCompleted)
                    {
                        Polls.Add(Poll);
                        return;
                    }

                    if (task.IsFaulted)
                        source.TrySetException(new InvalidOperationException("the game's request failed"));
                    else if (task.IsCanceled)
                        source.TrySetCanceled();
                    else
                        source.TrySetResult(task.Result);
                }
                catch (Exception e)
                {
                    source.TrySetException(e);
                }
            }

            Poll();
            return source.Task;
        }
    }
}
