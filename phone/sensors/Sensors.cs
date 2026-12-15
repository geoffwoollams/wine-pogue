// The phone's motion sensors (Microsoft.Devices.Sensors) over Windows' (Windows.Devices.Sensors). In phone mode Wine
// gives the accelerometer, gyrometer and orientation sensor from a game controller's motion sensor, or tilts the
// phone with the controller's left stick or the arrow keys, already turned into the phone's own frame for a game
// shown sideways. A reading is taken every TimeBetweenUpdates on a worker thread, as the phone's came.
using System;
using System.Threading;
using Microsoft.Xna.Framework;
using WinePogue.Phone;
using WS = Windows.Devices.Sensors;

namespace Microsoft.Devices.Sensors
{
    public abstract partial class SensorBase<TSensorReading> : IDisposable where TSensorReading : ISensorReading
    {
        Timer timer;
        TimeSpan interval = TimeSpan.FromMilliseconds(20);
        TSensorReading current;
        bool valid;
        internal bool started;
        EventHandler<SensorReadingEventArgs<TSensorReading>> changed;

        internal SensorBase() { }

        public TSensorReading CurrentValue { get { if (!started) Poll(false); return current; } }
        public bool IsDataValid => valid;
        public TimeSpan TimeBetweenUpdates
        {
            get => interval;
            set
            {
                if (value <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(value));
                interval = value < TimeSpan.FromMilliseconds(5) ? TimeSpan.FromMilliseconds(5) : value;
                timer?.Change(interval, interval);
            }
        }
        public event EventHandler<SensorReadingEventArgs<TSensorReading>> CurrentValueChanged { add => changed += value; remove => changed -= value; }

        // a reading now, or false when there is none
        internal abstract bool Read(out TSensorReading reading);
        internal virtual void Raised(TSensorReading reading) { }

        void Poll(bool raise)
        {
            if (!Read(out var r)) return;
            current = r; valid = true;
            if (!raise) return;
            changed?.Invoke(this, new SensorReadingEventArgs<TSensorReading> { SensorReading = r });
            Raised(r);
        }

        public virtual void Start()
        {
            if (started) return;
            started = true;
            timer = new Timer(_ => { try { Poll(true); } catch (Exception e) { Log.Write("sensor reading failed: " + e.Message); } }, null, TimeSpan.Zero, interval);
        }

        public virtual void Stop()
        {
            started = false;
            timer?.Dispose(); timer = null;
        }

        public void Dispose() { Stop(); GC.SuppressFinalize(this); }

        internal static DateTimeOffset Now => DateTimeOffset.Now;
    }

    public partial class SensorReadingEventArgs<T> : EventArgs where T : ISensorReading
    {
        public SensorReadingEventArgs() { }
        public T SensorReading { get; set; }
    }

    public sealed partial class Accelerometer : SensorBase<AccelerometerReading>
    {
        WS.Accelerometer sensor;
        EventHandler<AccelerometerReadingEventArgs> readingChanged;

        public Accelerometer() { sensor = Find(); }

        static WS.Accelerometer Find()
        {
            try { return WS.Accelerometer.GetDefault(); } catch (Exception e) { Log.Write("no accelerometer: " + e.Message); return null; }
        }

        // every phone had one: without a controller's tilt it lies flat, face up
        public static bool IsSupported => true;
        public SensorState State => started ? SensorState.Ready : SensorState.Ready;
        public event EventHandler<AccelerometerReadingEventArgs> ReadingChanged { add => readingChanged += value; remove => readingChanged -= value; }

        public new void Start() { base.Start(); }
        public new void Stop() { base.Stop(); }
        public new void Dispose() { base.Dispose(); }

        internal override bool Read(out AccelerometerReading reading)
        {
            var r = sensor?.GetCurrentReading();
            var a = r != null ? new Vector3((float)r.AccelerationX, (float)r.AccelerationY, (float)r.AccelerationZ) : new Vector3(0, 0, -1);
            reading = new AccelerometerReading(a, Now);
            return true;
        }

        internal override void Raised(AccelerometerReading reading) =>
            readingChanged?.Invoke(this, new AccelerometerReadingEventArgs(reading.Acceleration, reading.Timestamp));
    }

    public partial struct AccelerometerReading : ISensorReading
    {
        internal AccelerometerReading(Vector3 acceleration, DateTimeOffset time) { Acceleration = acceleration; Timestamp = time; }
        public DateTimeOffset Timestamp { get; }
        public Vector3 Acceleration { get; }
    }

    public partial class AccelerometerReadingEventArgs : EventArgs
    {
        internal AccelerometerReadingEventArgs(Vector3 a, DateTimeOffset time) { X = a.X; Y = a.Y; Z = a.Z; Timestamp = time; }
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public DateTimeOffset Timestamp { get; }
    }

    public sealed partial class Gyroscope : SensorBase<GyroscopeReading>
    {
        readonly WS.Gyrometer sensor;
        public Gyroscope() { sensor = Find(); if (sensor == null) throw new SensorFailedException("There is no gyroscope."); }
        static WS.Gyrometer Find() { try { return WS.Gyrometer.GetDefault(); } catch (Exception) { return null; } }
        public static bool IsSupported => Find() != null;
        internal override bool Read(out GyroscopeReading reading)
        {
            var r = sensor.GetCurrentReading();
            const float rad = (float)(Math.PI / 180);
            reading = r != null ? new GyroscopeReading(new Vector3((float)r.AngularVelocityX * rad, (float)r.AngularVelocityY * rad, (float)r.AngularVelocityZ * rad), Now) : default;
            return r != null;
        }
    }

    public partial struct GyroscopeReading : ISensorReading
    {
        internal GyroscopeReading(Vector3 rate, DateTimeOffset time) { RotationRate = rate; Timestamp = time; }
        public DateTimeOffset Timestamp { get; }
        public Vector3 RotationRate { get; }
    }

    // a PC has no magnetometer, and a controller none either
    public sealed partial class Compass : SensorBase<CompassReading>
    {
        public Compass() => throw new SensorFailedException("There is no compass.");
        public static bool IsSupported => false;
        public event EventHandler<CalibrationEventArgs> Calibrate { add { } remove { } }
        internal override bool Read(out CompassReading reading) { reading = default; return false; }
    }

    public partial struct CompassReading : ISensorReading
    {
        public DateTimeOffset Timestamp => default;
        public double HeadingAccuracy => 0;
        public double TrueHeading => 0;
        public Vector3 MagnetometerReading => default;
        public double MagneticHeading => 0;
    }

    // the phone's sensor fusion: attitude from the orientation sensor, gravity and the user's own acceleration from the accelerometer
    public sealed partial class Motion : SensorBase<MotionReading>
    {
        readonly WS.OrientationSensor orientation;
        readonly WS.Accelerometer accel;
        readonly WS.Gyrometer gyro;
        Vector3 gravity = new Vector3(0, 0, -1);

        public Motion()
        {
            try { orientation = WS.OrientationSensor.GetDefault(); accel = WS.Accelerometer.GetDefault(); gyro = WS.Gyrometer.GetDefault(); } catch (Exception) { }
            if (orientation == null || accel == null) throw new SensorFailedException("There is no motion sensor.");
        }
        public static bool IsSupported
        {
            get { try { return WS.OrientationSensor.GetDefault() != null && WS.Accelerometer.GetDefault() != null; } catch (Exception) { return false; } }
        }
        public event EventHandler<CalibrationEventArgs> Calibrate { add { } remove { } }

        internal override bool Read(out MotionReading reading)
        {
            var o = orientation.GetCurrentReading(); var a = accel.GetCurrentReading(); var g = gyro?.GetCurrentReading();
            if (o == null || a == null) { reading = default; return false; }
            var q = new Quaternion(o.Quaternion.X, o.Quaternion.Y, o.Quaternion.Z, o.Quaternion.W);
            var acc = new Vector3((float)a.AccelerationX, (float)a.AccelerationY, (float)a.AccelerationZ);
            gravity = Vector3.Lerp(gravity, acc, 0.1f);     /* the slow part of the acceleration is gravity */
            const float rad = (float)(Math.PI / 180);
            var rate = g != null ? new Vector3((float)g.AngularVelocityX * rad, (float)g.AngularVelocityY * rad, (float)g.AngularVelocityZ * rad) : Vector3.Zero;
            reading = new MotionReading(new AttitudeReading(q, Now), acc - gravity, gravity, rate, Now);
            return true;
        }
    }

    public partial struct MotionReading : ISensorReading
    {
        internal MotionReading(AttitudeReading attitude, Vector3 acceleration, Vector3 gravity, Vector3 rate, DateTimeOffset time)
        { Attitude = attitude; DeviceAcceleration = acceleration; Gravity = gravity; DeviceRotationRate = rate; Timestamp = time; }
        public DateTimeOffset Timestamp { get; }
        public AttitudeReading Attitude { get; }
        public Vector3 DeviceAcceleration { get; }
        public Vector3 Gravity { get; }
        public Vector3 DeviceRotationRate { get; }
    }

    public partial struct AttitudeReading : ISensorReading
    {
        internal AttitudeReading(Quaternion q, DateTimeOffset time)
        {
            Quaternion = q; Timestamp = time; RotationMatrix = Matrix.CreateFromQuaternion(q);
            // yaw about z, pitch about x, roll about y: the phone's own axes
            Pitch = (float)Math.Asin(Math.Max(-1, Math.Min(1, 2 * (q.W * q.X + q.Y * q.Z))));
            Roll = (float)Math.Atan2(2 * (q.W * q.Y - q.X * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
            Yaw = (float)Math.Atan2(2 * (q.W * q.Z - q.X * q.Y), 1 - 2 * (q.X * q.X + q.Z * q.Z));
        }
        public DateTimeOffset Timestamp { get; }
        public float Yaw { get; }
        public float Pitch { get; }
        public float Roll { get; }
        public Quaternion Quaternion { get; }
        public Matrix RotationMatrix { get; }
    }

    public partial class CalibrationEventArgs : EventArgs { public CalibrationEventArgs() { } }

    public partial class SensorFailedException : Exception
    {
        internal SensorFailedException() { }
        internal SensorFailedException(string message) : base(message) { }
        public int ErrorId => 0;
    }
}
