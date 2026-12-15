using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;

namespace Microsoft.Xna.Framework.Input.Touch
{
    public static partial class TouchPanel
    {
        struct Event { public int Id; public TouchLocationState State; public Vector2 Position; }
        sealed class Touch { public int Id; public TouchLocationState State, PrevState; public Vector2 Position, PrevPosition; }

        static readonly object sync = new object();
        static readonly List<Event> pending = new List<Event>();
        static readonly List<Touch> touches = new List<Touch>();
        static TouchCollection current = new TouchCollection(new TouchLocation[0]);
        static int nextId = 1;
        static readonly Dictionary<int, int> ids = new Dictionary<int, int>();
        static readonly Queue<GestureSample> gestures = new Queue<GestureSample>();
        static readonly Stopwatch clock = Stopwatch.StartNew();

        public static GestureType EnabledGestures { get; set; }
        public static bool IsGestureAvailable { get { lock (sync) return gestures.Count > 0; } }
        public static IntPtr WindowHandle { get; set; }
        public static DisplayOrientation DisplayOrientation { get; set; }
        public static int DisplayWidth { get; set; } = 800;
        public static int DisplayHeight { get; set; } = 480;
        public static TouchPanelCapabilities GetCapabilities() => new TouchPanelCapabilities(4);
        public static GestureSample ReadGesture()
        {
            lock (sync)
            {
                if (gestures.Count == 0) throw new InvalidOperationException("No gesture is available: check IsGestureAvailable first.");
                return gestures.Dequeue();
            }
        }
        public static TouchCollection GetState() { lock (sync) return current; }

        /* a pointer event in window pixels, already put on the back buffer */
        internal static void AddEvent(int pointer, TouchLocationState state, Vector2 position) => AddBackBufferEvent(pointer, state, position);
        internal static void AddBackBufferEvent(int pointer, TouchLocationState state, Vector2 position)
        {
            lock (sync) pending.Add(new Event { Id = pointer, State = state, Position = position });
        }

        /* once a frame, before the game's Update: the touches as the game sees them this frame */
        internal static void NextFrame()
        {
            lock (sync)
            {
                // released touches are gone; pressed ones are now moving
                touches.RemoveAll(t => t.State == TouchLocationState.Released);
                foreach (var t in touches) { t.PrevState = t.State; t.PrevPosition = t.Position; if (t.State == TouchLocationState.Pressed) t.State = TouchLocationState.Moved; }
                int used = 0;
                for (; used < pending.Count; used++)
                {
                    var e = pending[used];
                    var t = touches.Find(x => ids.TryGetValue(e.Id, out int id) && x.Id == id);
                    if (e.State == TouchLocationState.Pressed)
                    {
                        if (t != null) { t.Position = e.Position; continue; }
                        ids[e.Id] = nextId;
                        touches.Add(new Touch { Id = nextId++, State = TouchLocationState.Pressed, PrevState = TouchLocationState.Invalid, Position = e.Position, PrevPosition = e.Position });
                        Gestures.Pressed(ids[e.Id], e.Position, Now);
                    }
                    else if (t == null) continue;
                    else if (e.State == TouchLocationState.Moved)
                    {
                        t.Position = e.Position;
                        Gestures.Moved(t.Id, e.Position, Now);
                    }
                    else
                    {
                        // pressed and let go before the game saw it: it sees the press this frame, the release the next
                        if (t.State == TouchLocationState.Pressed) break;
                        t.Position = e.Position;
                        t.State = TouchLocationState.Released;
                        Gestures.Released(t.Id, e.Position, Now);
                        ids.Remove(e.Id);
                    }
                }
                pending.RemoveRange(0, used);
                Gestures.Tick(Now);
                var arr = new TouchLocation[touches.Count];
                for (int i = 0; i < arr.Length; i++)
                {
                    var t = touches[i];
                    arr[i] = new TouchLocation(t.Id, t.State, t.Position, t.PrevState, t.PrevPosition);
                }
                current = new TouchCollection(arr);
                // the phone's mouse follows the first finger
                if (arr.Length > 0) Mouse.Touch(arr[0].Position, arr[0].State != TouchLocationState.Released);
            }
        }
        static TimeSpan Now => clock.Elapsed;
        internal static void Gesture(GestureSample g) { if ((EnabledGestures & g.GestureType) != 0) gestures.Enqueue(g); }
        internal static void ClearGestures() { lock (sync) gestures.Clear(); }
    }

    /* the phone's gestures from the touches */
    internal static class Gestures
    {
        const float DragThreshold = 36, FlickVelocity = 500;
        static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(1000), DoubleTapTime = TimeSpan.FromMilliseconds(400);
        sealed class Finger { public int Id; public Vector2 Start, Pos, Last; public TimeSpan StartTime, LastTime; public Vector2 Velocity; public bool Dragging, Held; }
        static readonly List<Finger> fingers = new List<Finger>();
        static GestureType dragKind;
        static bool pinching;
        static TimeSpan lastTapTime = TimeSpan.FromDays(-1);
        static Vector2 lastTapPos;

        static void Emit(GestureType t, TimeSpan time, Vector2 p, Vector2 p2, Vector2 d, Vector2 d2) => TouchPanel.Gesture(new GestureSample(t, time, p, p2, d, d2));

        public static void Pressed(int id, Vector2 p, TimeSpan now)
        {
            fingers.Add(new Finger { Id = id, Start = p, Pos = p, Last = p, StartTime = now, LastTime = now });
            if (fingers.Count == 2) pinching = (TouchPanel.EnabledGestures & GestureType.Pinch) != 0;
            if (fingers.Count == 1 && now - lastTapTime < DoubleTapTime && Vector2.Distance(p, lastTapPos) < DragThreshold)
            {
                Emit(GestureType.DoubleTap, now, p, Vector2.Zero, Vector2.Zero, Vector2.Zero);
                lastTapTime = TimeSpan.FromDays(-1);
                fingers[0].Held = true;   // no tap or hold for this touch
            }
        }

        public static void Moved(int id, Vector2 p, TimeSpan now)
        {
            var f = fingers.Find(x => x.Id == id);
            if (f == null) return;
            var delta = p - f.Pos;
            double dt = (now - f.LastTime).TotalSeconds;
            if (dt > 0) f.Velocity = Vector2.Lerp(f.Velocity, delta / (float)dt, 0.5f);
            f.Last = f.Pos;
            f.Pos = p;
            f.LastTime = now;
            if (pinching && fingers.Count >= 2)
            {
                var a = fingers[0]; var b = fingers[1];
                Emit(GestureType.Pinch, now, a.Pos, b.Pos, a.Pos - a.Last, b.Pos - b.Last);
                return;
            }
            if (!f.Dragging && Vector2.Distance(f.Pos, f.Start) > DragThreshold)
            {
                f.Dragging = true;
                var e = TouchPanel.EnabledGestures;
                var d = f.Pos - f.Start;
                if ((e & GestureType.HorizontalDrag) != 0 && Math.Abs(d.X) >= Math.Abs(d.Y)) dragKind = GestureType.HorizontalDrag;
                else if ((e & GestureType.VerticalDrag) != 0 && Math.Abs(d.Y) > Math.Abs(d.X)) dragKind = GestureType.VerticalDrag;
                else if ((e & GestureType.FreeDrag) != 0) dragKind = GestureType.FreeDrag;
                else dragKind = GestureType.None;
            }
            if (f.Dragging && dragKind != GestureType.None && fingers.Count == 1)
            {
                var d = dragKind == GestureType.HorizontalDrag ? new Vector2(delta.X, 0) : dragKind == GestureType.VerticalDrag ? new Vector2(0, delta.Y) : delta;
                Emit(dragKind, now, f.Pos, Vector2.Zero, d, Vector2.Zero);
            }
        }

        public static void Released(int id, Vector2 p, TimeSpan now)
        {
            var f = fingers.Find(x => x.Id == id);
            if (f == null) return;
            fingers.Remove(f);
            if (pinching)
            {
                if (fingers.Count < 2) { pinching = false; Emit(GestureType.PinchComplete, now, Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero); }
                return;
            }
            if (f.Dragging)
            {
                if (f.Velocity.Length() > FlickVelocity) Emit(GestureType.Flick, now, Vector2.Zero, Vector2.Zero, f.Velocity, Vector2.Zero);
                if (dragKind != GestureType.None) Emit(GestureType.DragComplete, now, Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero);
                dragKind = GestureType.None;
                return;
            }
            if (!f.Held)
            {
                Emit(GestureType.Tap, now, f.Start, Vector2.Zero, Vector2.Zero, Vector2.Zero);
                lastTapTime = now;
                lastTapPos = f.Start;
            }
        }

        public static void Tick(TimeSpan now)
        {
            foreach (var f in fingers)
                if (!f.Held && !f.Dragging && !pinching && now - f.StartTime > HoldTime)
                {
                    f.Held = true;
                    Emit(GestureType.Hold, now, f.Pos, Vector2.Zero, Vector2.Zero, Vector2.Zero);
                }
        }
    }

    public partial struct GestureSample
    {
        public GestureSample(GestureType gestureType, TimeSpan timestamp, Vector2 position, Vector2 position2, Vector2 delta, Vector2 delta2)
        {
            GestureType = gestureType; Timestamp = timestamp; Position = position; Position2 = position2; Delta = delta; Delta2 = delta2;
        }
        public GestureType GestureType { get; }
        public TimeSpan Timestamp { get; }
        public Vector2 Position { get; }
        public Vector2 Position2 { get; }
        public Vector2 Delta { get; }
        public Vector2 Delta2 { get; }
    }

    public partial struct TouchPanelCapabilities
    {
        readonly int max;
        internal TouchPanelCapabilities(int max) { this.max = max; }
        public bool IsConnected => true;
        public int MaximumTouchCount => max;
    }

    public partial struct TouchLocation : IEquatable<TouchLocation>
    {
        readonly int id;
        readonly TouchLocationState state, prevState;
        readonly Vector2 position, prevPosition;
        public TouchLocation(int id, TouchLocationState state, Vector2 position) : this(id, state, position, TouchLocationState.Invalid, Vector2.Zero) { }
        public TouchLocation(int id, TouchLocationState state, Vector2 position, TouchLocationState previousState, Vector2 previousPosition)
        {
            this.id = id; this.state = state; this.position = position; prevState = previousState; prevPosition = previousPosition;
        }
        public TouchLocationState State => state;
        public int Id => id;
        public Vector2 Position => position;
        public bool TryGetPreviousLocation(out TouchLocation previousLocation)
        {
            if (prevState == TouchLocationState.Invalid) { previousLocation = new TouchLocation(id, TouchLocationState.Invalid, Vector2.Zero); return false; }
            previousLocation = new TouchLocation(id, prevState, prevPosition);
            return true;
        }
        public override string ToString() => $"{{Position:{position}}}";
        public bool Equals(TouchLocation other) => id == other.id && state == other.state && position == other.position;
        public override bool Equals(object obj) => obj is TouchLocation t && Equals(t);
        public override int GetHashCode() => id;
        public static bool operator ==(TouchLocation value1, TouchLocation value2) => value1.Equals(value2);
        public static bool operator !=(TouchLocation value1, TouchLocation value2) => !value1.Equals(value2);
    }

    public partial struct TouchCollection : IList<TouchLocation>
    {
        readonly TouchLocation[] touches;
        public TouchCollection(TouchLocation[] touches) { this.touches = touches ?? throw new ArgumentNullException(nameof(touches)); }
        TouchLocation[] T => touches ?? Array.Empty<TouchLocation>();
        public bool IsConnected => true;
        public TouchLocation this[int index] { get => T[index]; set => throw new NotSupportedException(); }
        public int Count => T.Length;
        public bool IsReadOnly => true;
        public bool FindById(int id, out TouchLocation touchLocation)
        {
            foreach (var t in T) if (t.Id == id) { touchLocation = t; return true; }
            touchLocation = default;
            return false;
        }
        public int IndexOf(TouchLocation item) => Array.IndexOf(T, item);
        public void Insert(int index, TouchLocation item) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
        public void Add(TouchLocation item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(TouchLocation item) => IndexOf(item) >= 0;
        public void CopyTo(TouchLocation[] array, int arrayIndex) => T.CopyTo(array, arrayIndex);
        public bool Remove(TouchLocation item) => throw new NotSupportedException();
        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<TouchLocation> IEnumerable<TouchLocation>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);

        public partial struct Enumerator : IEnumerator<TouchLocation>
        {
            readonly TouchCollection collection;
            int position;
            internal Enumerator(TouchCollection collection) { this.collection = collection; position = -1; }
            public TouchLocation Current => collection[position];
            public bool MoveNext() => ++position < collection.Count;
            object IEnumerator.Current => Current;
            void IEnumerator.Reset() { position = -1; }
            public void Dispose() { }
        }
    }
}
