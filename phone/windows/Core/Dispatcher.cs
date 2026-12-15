// The UI thread's dispatcher: work queued from any thread (BeginInvoke, async continuations) and DispatcherTimers,
// run by the phone's frame loop (a Silverlight page's, or an XNA game's Game.Tick).
using System;
using System.Collections.Generic;
using System.Threading;

namespace System.Windows.Threading
{
    public sealed partial class Dispatcher
    {
        internal static readonly Dispatcher Main = new Dispatcher();
        readonly Queue<Action> queue = new Queue<Action>();
        internal int ThreadId = -1;

        internal Dispatcher() { }

        public bool CheckAccess() => ThreadId == -1 || Thread.CurrentThread.ManagedThreadId == ThreadId;

        public DispatcherOperation BeginInvoke(Action a)
        {
            if (a == null) throw new ArgumentNullException(nameof(a));
            lock (queue) queue.Enqueue(a);
            return new DispatcherOperation();
        }
        /* a after ms milliseconds (a timer of its own) */
        internal void BeginInvokeLater(Action a, int ms)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); a(); };
            t.Start();
        }
        public DispatcherOperation BeginInvoke(Delegate d, params object[] args)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            return BeginInvoke(() =>
            {
                try { d.DynamicInvoke(args); }
                catch (System.Reflection.TargetInvocationException e) when (e.InnerException != null)
                { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); }
            });
        }

        /* the work queued so far (not what that work queues again: the next frame runs it) */
        internal void Pump()
        {
            int n;
            lock (queue) n = queue.Count;
            while (n-- > 0)
            {
                Action a;
                lock (queue) { if (queue.Count == 0) break; a = queue.Dequeue(); }
                try { a(); }
                catch (Exception e) { if (!Application.ReportUnhandled(e)) throw; }
            }
        }
    }

    public sealed partial class DispatcherOperation
    {
        internal DispatcherOperation() { }
    }

    public partial class DispatcherTimer
    {
        static readonly List<DispatcherTimer> running = new List<DispatcherTimer>();
        DateTime due;
        bool enabled;
        TimeSpan interval;

        public DispatcherTimer() { }
        public TimeSpan Interval
        {
            get => interval;
            set { if (value.Ticks < 0) throw new ArgumentOutOfRangeException(nameof(value)); interval = value; due = DateTime.UtcNow + value; }
        }
        public bool IsEnabled => enabled;
        public event EventHandler Tick;

        public void Start()
        {
            due = DateTime.UtcNow + interval;
            if (enabled) return;
            enabled = true;
            lock (running) running.Add(this);
        }
        public void Stop()
        {
            enabled = false;
            lock (running) running.Remove(this);
        }

        internal static void RunDue()
        {
            DispatcherTimer[] timers;
            lock (running) { if (running.Count == 0) return; timers = running.ToArray(); }
            var now = DateTime.UtcNow;
            foreach (var t in timers)
            {
                if (!t.enabled || now < t.due) continue;
                t.due = now + (t.interval.Ticks > 0 ? t.interval : TimeSpan.FromMilliseconds(1));
                try { t.Tick?.Invoke(t, EventArgs.Empty); }
                catch (Exception e) { if (!Application.ReportUnhandled(e)) throw; }
            }
        }
    }

    public sealed partial class DispatcherSynchronizationContext : SynchronizationContext
    {
        readonly Dispatcher dispatcher;
        public DispatcherSynchronizationContext() : this(Dispatcher.Main) { }
        public DispatcherSynchronizationContext(Dispatcher dispatcher) { this.dispatcher = dispatcher ?? Dispatcher.Main; }
        public override SynchronizationContext CreateCopy() => new DispatcherSynchronizationContext(dispatcher);
        public override void Post(SendOrPostCallback d, object state) => dispatcher.BeginInvoke(() => d(state));
        public override void Send(SendOrPostCallback d, object state)
        {
            if (dispatcher.CheckAccess()) { d(state); return; }
            using var done = new ManualResetEventSlim();
            Exception error = null;
            dispatcher.BeginInvoke(() => { try { d(state); } catch (Exception e) { error = e; } finally { done.Set(); } });
            done.Wait();
            if (error != null) throw error;
        }
    }
}

namespace WinePogue.Phone
{
    /* what the phone's frame loop calls on the UI thread (the host's Silverlight view, or Game.Tick for an XNA game) */
    public static class UiThread
    {
        /* this thread is the UI thread: the dispatcher's, with its synchronization context (await comes back here) */
        public static void Claim()
        {
            System.Windows.Threading.Dispatcher.Main.ThreadId = Thread.CurrentThread.ManagedThreadId;
            if (!(SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext))
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        }
        /* queued work and due timers */
        public static void Pump()
        {
            var d = System.Windows.Threading.Dispatcher.Main;
            if (d.ThreadId == -1) Claim();
            else if (d.ThreadId != Thread.CurrentThread.ManagedThreadId) return;
            System.Windows.Threading.DispatcherTimer.RunDue();
            d.Pump();
        }
    }
}
