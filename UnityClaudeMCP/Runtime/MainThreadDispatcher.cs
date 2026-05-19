// Marshals work from the HTTP background thread onto Unity's main thread.
// Unity API is main-thread-only, exactly like Blender's bpy (the Blender
// addon solved this with bpy.app.timers + threading.Event; this is the C#
// equivalent: a queue drained by Pump() from EditorApplication.update or
// MonoBehaviour.Update, with a blocking handoff for the calling thread).

using System;
using System.Collections.Generic;
using System.Threading;

namespace ClaudeMcp
{
    public static class MainThreadDispatcher
    {
        private sealed class WorkItem
        {
            public Func<object> Work;
            public object Result;
            public string Error;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        private static readonly Queue<WorkItem> _queue = new Queue<WorkItem>();
        private static readonly object _lock = new object();

        /// Called from the HTTP thread. Blocks until the main thread runs
        /// 'work' (or the timeout elapses). Returns the work's return value;
        /// 'error' is set instead if it threw or timed out.
        public static object Run(Func<object> work, double timeoutSeconds, out string error)
        {
            var item = new WorkItem { Work = work };
            lock (_lock) { _queue.Enqueue(item); }

            if (!item.Done.Wait(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                error = $"Timeout ({timeoutSeconds}s): il main thread di Unity non ha risposto. " +
                        "Editor in compilazione, in pausa, o senza focus?";
                return null;
            }

            error = item.Error;
            return item.Result;
        }

        /// Called from the Unity main thread once per editor/frame tick.
        public static void Pump()
        {
            // Snapshot to avoid holding the lock while running user work.
            WorkItem[] batch;
            lock (_lock)
            {
                if (_queue.Count == 0) return;
                batch = _queue.ToArray();
                _queue.Clear();
            }

            foreach (var item in batch)
            {
                try
                {
                    item.Result = item.Work();
                }
                catch (Exception ex)
                {
                    item.Error = ex.ToString();
                }
                finally
                {
                    item.Done.Set();
                }
            }
        }

        /// Releases anything still waiting (used on shutdown / domain reload
        /// so HTTP threads don't hang forever).
        public static void DrainCancel()
        {
            lock (_lock)
            {
                while (_queue.Count > 0)
                {
                    var item = _queue.Dequeue();
                    item.Error = "Server in arresto (domain reload o stop).";
                    item.Done.Set();
                }
            }
        }
    }
}
