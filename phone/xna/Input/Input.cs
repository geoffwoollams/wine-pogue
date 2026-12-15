// XNA's input on the phone: the touch screen (pointer events, the mouse touching with its left button), the phone's
// Back button (Escape, Backspace, a controller's B or View/Share button), the keyboard, and controllers (Xbox and
// PlayStation, through Windows.Gaming.Input) as the phone's GamePad for player one.
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Input.Touch;
using WinePogue.Phone;

namespace Microsoft.Xna.Framework.Input
{
    public static partial class Keyboard
    {
        static readonly HashSet<Keys> down = new HashSet<Keys>();
        internal static void Set(Keys key, bool isDown) { lock (down) { if (isDown) down.Add(key); else down.Remove(key); } }
        public static KeyboardState GetState() { lock (down) return new KeyboardState(new List<Keys>(down).ToArray()); }
        public static KeyboardState GetState(PlayerIndex playerIndex) => playerIndex == PlayerIndex.One ? GetState() : new KeyboardState();
    }

    public partial struct KeyboardState
    {
        // 256 keys as 8 words
        uint k0, k1, k2, k3, k4, k5, k6, k7;
        public KeyboardState(params Keys[] keys)
        {
            k0 = k1 = k2 = k3 = k4 = k5 = k6 = k7 = 0;
            if (keys != null) foreach (var k in keys) Set(k);
        }
        void Set(Keys key)
        {
            int n = (int)key & 255;
            uint bit = 1u << (n & 31);
            switch (n >> 5) { case 0: k0 |= bit; break; case 1: k1 |= bit; break; case 2: k2 |= bit; break; case 3: k3 |= bit; break; case 4: k4 |= bit; break; case 5: k5 |= bit; break; case 6: k6 |= bit; break; default: k7 |= bit; break; }
        }
        uint Word(int i) => i switch { 0 => k0, 1 => k1, 2 => k2, 3 => k3, 4 => k4, 5 => k5, 6 => k6, _ => k7 };
        public KeyState this[Keys key] => IsKeyDown(key) ? KeyState.Down : KeyState.Up;
        public bool IsKeyDown(Keys key) { int n = (int)key & 255; return (Word(n >> 5) & (1u << (n & 31))) != 0; }
        public bool IsKeyUp(Keys key) => !IsKeyDown(key);
        public Keys[] GetPressedKeys()
        {
            var r = new List<Keys>();
            for (int i = 0; i < 256; i++) if ((Word(i >> 5) & (1u << (i & 31))) != 0) r.Add((Keys)i);
            return r.ToArray();
        }
        public override int GetHashCode() => (int)(k0 ^ k1 ^ k2 ^ k3 ^ k4 ^ k5 ^ k6 ^ k7);
        public override bool Equals(object obj) => obj is KeyboardState s && this == s;
        public static bool operator ==(KeyboardState a, KeyboardState b)
            => a.k0 == b.k0 && a.k1 == b.k1 && a.k2 == b.k2 && a.k3 == b.k3 && a.k4 == b.k4 && a.k5 == b.k5 && a.k6 == b.k6 && a.k7 == b.k7;
        public static bool operator !=(KeyboardState a, KeyboardState b) => !(a == b);
    }

    public static partial class Mouse
    {
        static MouseState state;
        static int wheel;
        public static IntPtr WindowHandle { get; set; }
        public static MouseState GetState() => state;
        public static void SetPosition(int x, int y) => state = new MouseState(x, y, wheel, state.LeftButton, state.MiddleButton, state.RightButton, ButtonState.Released, ButtonState.Released);
        /* a pointer in window pixels */
        internal static void Set(int x, int y, bool left, bool right, bool middle)
        {
            var p = Graphics.GraphicsDevice.WindowToBackBuffer(new Vector2(x, y));
            state = new MouseState((int)p.X, (int)p.Y, wheel, B(left), B(middle), B(right), ButtonState.Released, ButtonState.Released);
        }
        /* the phone's mouse is its first finger */
        internal static void Touch(Vector2 backBufferPosition, bool down)
            => state = new MouseState((int)backBufferPosition.X, (int)backBufferPosition.Y, wheel, B(down), ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        internal static void Wheel(int delta)
        {
            wheel += delta;
            state = new MouseState(state.X, state.Y, wheel, state.LeftButton, state.MiddleButton, state.RightButton, state.XButton1, state.XButton2);
        }
        static ButtonState B(bool b) => b ? ButtonState.Pressed : ButtonState.Released;
    }

    public partial struct MouseState
    {
        public MouseState(int x, int y, int scrollWheel, ButtonState leftButton, ButtonState middleButton, ButtonState rightButton, ButtonState xButton1, ButtonState xButton2)
        {
            X = x; Y = y; ScrollWheelValue = scrollWheel; LeftButton = leftButton; MiddleButton = middleButton; RightButton = rightButton; XButton1 = xButton1; XButton2 = xButton2;
        }
        public int X { get; }
        public int Y { get; }
        public ButtonState LeftButton { get; }
        public ButtonState RightButton { get; }
        public ButtonState MiddleButton { get; }
        public ButtonState XButton1 { get; }
        public ButtonState XButton2 { get; }
        public int ScrollWheelValue { get; }
        public override int GetHashCode() => HashCode.Combine(X, Y, ScrollWheelValue, LeftButton, RightButton, MiddleButton);
        public override string ToString() => $"{{X:{X} Y:{Y} LeftButton:{LeftButton} MiddleButton:{MiddleButton} RightButton:{RightButton} ScrollWheelValue:{ScrollWheelValue}}}";
        public override bool Equals(object obj) => obj is MouseState s && this == s;
        public static bool operator ==(MouseState l, MouseState r)
            => l.X == r.X && l.Y == r.Y && l.ScrollWheelValue == r.ScrollWheelValue && l.LeftButton == r.LeftButton && l.RightButton == r.RightButton
               && l.MiddleButton == r.MiddleButton && l.XButton1 == r.XButton1 && l.XButton2 == r.XButton2;
        public static bool operator !=(MouseState l, MouseState r) => !(l == r);
    }

    public static partial class GamePad
    {
        static bool backKey, backLatched, backRead;
        static Buttons padButtons;
        static Vector2 leftStick, rightStick;
        static float leftTrigger, rightTrigger;
        static bool padConnected;
        static int packet;
        static Windows.Gaming.Input.Gamepad pad;
        static bool gamingInputBroken;

        internal static void BackKey(bool down) { if (down && !backKey) backLatched = true; backKey = down; }
        internal static void BackPressedOnce() { backLatched = true; }

        /* once a frame: the controllers' state, and a Back press that was seen ends its latch */
        internal static void PollControllers()
        {
            if (backRead && !backKey) backLatched = false;
            backRead = false;
            if (gamingInputBroken) return;
            try
            {
                var pads = Windows.Gaming.Input.Gamepad.Gamepads;
                pad = pads.Count > 0 ? pads[0] : null;
                padConnected = pad != null;
                if (pad == null) { padButtons = 0; leftStick = rightStick = Vector2.Zero; leftTrigger = rightTrigger = 0; return; }
                var r = pad.GetCurrentReading();
                var b = r.Buttons;
                Buttons x = 0;
                void M(Windows.Gaming.Input.GamepadButtons g, Buttons to) { if ((b & g) != 0) x |= to; }
                M(Windows.Gaming.Input.GamepadButtons.A, Buttons.A); M(Windows.Gaming.Input.GamepadButtons.B, Buttons.B);
                M(Windows.Gaming.Input.GamepadButtons.X, Buttons.X); M(Windows.Gaming.Input.GamepadButtons.Y, Buttons.Y);
                M(Windows.Gaming.Input.GamepadButtons.Menu, Buttons.Start); M(Windows.Gaming.Input.GamepadButtons.View, Buttons.Back);
                M(Windows.Gaming.Input.GamepadButtons.LeftShoulder, Buttons.LeftShoulder); M(Windows.Gaming.Input.GamepadButtons.RightShoulder, Buttons.RightShoulder);
                M(Windows.Gaming.Input.GamepadButtons.LeftThumbstick, Buttons.LeftStick); M(Windows.Gaming.Input.GamepadButtons.RightThumbstick, Buttons.RightStick);
                M(Windows.Gaming.Input.GamepadButtons.DPadUp, Buttons.DPadUp); M(Windows.Gaming.Input.GamepadButtons.DPadDown, Buttons.DPadDown);
                M(Windows.Gaming.Input.GamepadButtons.DPadLeft, Buttons.DPadLeft); M(Windows.Gaming.Input.GamepadButtons.DPadRight, Buttons.DPadRight);
                // the phone's Back button: B or View/Share
                bool back = (b & (Windows.Gaming.Input.GamepadButtons.B | Windows.Gaming.Input.GamepadButtons.View)) != 0;
                if (back && (padButtons & Buttons.Back) == 0) backLatched = true;
                if (back) x |= Buttons.Back;
                if (x != padButtons) packet++;
                padButtons = x;
                leftStick = new Vector2((float)r.LeftThumbstickX, (float)r.LeftThumbstickY);
                rightStick = new Vector2((float)r.RightThumbstickX, (float)r.RightThumbstickY);
                leftTrigger = (float)r.LeftTrigger; rightTrigger = (float)r.RightTrigger;
                ControllerTouch.Update(padButtons, leftStick, rightStick, leftTrigger, rightTrigger);
            }
            catch (Exception e)
            {
                gamingInputBroken = true;
                Log.Write("no controllers: " + e.Message);
            }
        }

        public static GamePadState GetState(PlayerIndex playerIndex) => GetState(playerIndex, GamePadDeadZone.IndependentAxes);
        public static GamePadState GetState(PlayerIndex playerIndex, GamePadDeadZone deadZoneMode)
        {
            if (playerIndex != PlayerIndex.One) return new GamePadState();
            var b = padButtons;
            if (backKey || backLatched) { b |= Buttons.Back; backRead = true; }
            var l = DeadZone(leftStick, deadZoneMode);
            var r = DeadZone(rightStick, deadZoneMode);
            var s = new GamePadState(new GamePadThumbSticks(l, r), new GamePadTriggers(leftTrigger, rightTrigger), new GamePadButtons(b),
                new GamePadDPad(P(b, Buttons.DPadUp), P(b, Buttons.DPadDown), P(b, Buttons.DPadLeft), P(b, Buttons.DPadRight)));
            s.connected = true;
            s.packet = packet;
            return s;
        }
        static ButtonState P(Buttons b, Buttons m) => (b & m) != 0 ? ButtonState.Pressed : ButtonState.Released;
        static Vector2 DeadZone(Vector2 v, GamePadDeadZone mode)
        {
            const float dz = 0.24f;
            switch (mode)
            {
                case GamePadDeadZone.None: return v;
                case GamePadDeadZone.Circular:
                    float len = v.Length();
                    return len < dz ? Vector2.Zero : v * ((len - dz) / (1 - dz) / len);
                default:
                    float A(float a) => Math.Abs(a) < dz ? 0 : Math.Sign(a) * (Math.Abs(a) - dz) / (1 - dz);
                    return new Vector2(A(v.X), A(v.Y));
            }
        }
        public static GamePadCapabilities GetCapabilities(PlayerIndex playerIndex)
            => new GamePadCapabilities { connected = playerIndex == PlayerIndex.One, full = padConnected && playerIndex == PlayerIndex.One };
        public static bool SetVibration(PlayerIndex playerIndex, float leftMotor, float rightMotor)
        {
            if (pad == null || playerIndex != PlayerIndex.One) return false;
            try { pad.Vibration = new Windows.Gaming.Input.GamepadVibration { LeftMotor = leftMotor, RightMotor = rightMotor }; return true; }
            catch { return false; }
        }
        internal static void Vibrate(double strength)
        {
            if (pad == null) return;
            try { pad.Vibration = new Windows.Gaming.Input.GamepadVibration { LeftMotor = strength, RightMotor = strength }; } catch { }
        }
    }

    public partial struct GamePadButtons
    {
        internal Buttons buttons;
        public GamePadButtons(Buttons buttons) { this.buttons = buttons; }
        ButtonState S(Buttons b) => (buttons & b) != 0 ? ButtonState.Pressed : ButtonState.Released;
        public ButtonState A => S(Buttons.A);
        public ButtonState B => S(Buttons.B);
        public ButtonState Back => S(Buttons.Back);
        public ButtonState X => S(Buttons.X);
        public ButtonState Y => S(Buttons.Y);
        public ButtonState Start => S(Buttons.Start);
        public ButtonState LeftShoulder => S(Buttons.LeftShoulder);
        public ButtonState LeftStick => S(Buttons.LeftStick);
        public ButtonState RightShoulder => S(Buttons.RightShoulder);
        public ButtonState RightStick => S(Buttons.RightStick);
        public ButtonState BigButton => S(Buttons.BigButton);
        public override bool Equals(object obj) => obj is GamePadButtons b && b.buttons == buttons;
        public override int GetHashCode() => (int)buttons;
        public override string ToString() => "{Buttons:" + buttons + "}";
        public static bool operator ==(GamePadButtons left, GamePadButtons right) => left.buttons == right.buttons;
        public static bool operator !=(GamePadButtons left, GamePadButtons right) => left.buttons != right.buttons;
    }

    public partial struct GamePadCapabilities
    {
        internal bool connected, full;
        public GamePadType GamePadType => GamePadType.GamePad;
        public bool IsConnected => connected;
        public bool HasAButton => full;
        public bool HasBackButton => connected;
        public bool HasBButton => full;
        public bool HasDPadDownButton => full;
        public bool HasDPadLeftButton => full;
        public bool HasDPadRightButton => full;
        public bool HasDPadUpButton => full;
        public bool HasLeftShoulderButton => full;
        public bool HasLeftStickButton => full;
        public bool HasRightShoulderButton => full;
        public bool HasRightStickButton => full;
        public bool HasStartButton => full;
        public bool HasXButton => full;
        public bool HasYButton => full;
        public bool HasBigButton => false;
        public bool HasLeftXThumbStick => full;
        public bool HasLeftYThumbStick => full;
        public bool HasRightXThumbStick => full;
        public bool HasRightYThumbStick => full;
        public bool HasLeftTrigger => full;
        public bool HasRightTrigger => full;
        public bool HasLeftVibrationMotor => full;
        public bool HasRightVibrationMotor => full;
        public bool HasVoiceSupport => false;
    }

    public partial struct GamePadDPad
    {
        public GamePadDPad(ButtonState upValue, ButtonState downValue, ButtonState leftValue, ButtonState rightValue) { Up = upValue; Down = downValue; Left = leftValue; Right = rightValue; }
        public ButtonState Up { get; }
        public ButtonState Down { get; }
        public ButtonState Right { get; }
        public ButtonState Left { get; }
        public override bool Equals(object obj) => obj is GamePadDPad d && this == d;
        public override int GetHashCode() => HashCode.Combine(Up, Down, Left, Right);
        public override string ToString() => $"{{Up:{Up} Down:{Down} Left:{Left} Right:{Right}}}";
        public static bool operator ==(GamePadDPad l, GamePadDPad r) => l.Up == r.Up && l.Down == r.Down && l.Left == r.Left && l.Right == r.Right;
        public static bool operator !=(GamePadDPad l, GamePadDPad r) => !(l == r);
    }

    public partial struct GamePadThumbSticks
    {
        public GamePadThumbSticks(Vector2 leftThumbstick, Vector2 rightThumbstick)
        {
            Left = Vector2.Clamp(leftThumbstick, -Vector2.One, Vector2.One); Right = Vector2.Clamp(rightThumbstick, -Vector2.One, Vector2.One);
        }
        public Vector2 Left { get; }
        public Vector2 Right { get; }
        public override bool Equals(object obj) => obj is GamePadThumbSticks t && this == t;
        public override int GetHashCode() => HashCode.Combine(Left, Right);
        public override string ToString() => $"{{Left:{Left} Right:{Right}}}";
        public static bool operator ==(GamePadThumbSticks l, GamePadThumbSticks r) => l.Left == r.Left && l.Right == r.Right;
        public static bool operator !=(GamePadThumbSticks l, GamePadThumbSticks r) => !(l == r);
    }

    public partial struct GamePadTriggers
    {
        public GamePadTriggers(float leftTrigger, float rightTrigger) { Left = MathHelper.Clamp(leftTrigger, 0, 1); Right = MathHelper.Clamp(rightTrigger, 0, 1); }
        public float Left { get; }
        public float Right { get; }
        public override bool Equals(object obj) => obj is GamePadTriggers t && this == t;
        public override int GetHashCode() => HashCode.Combine(Left, Right);
        public override string ToString() => $"{{Left:{Left} Right:{Right}}}";
        public static bool operator ==(GamePadTriggers l, GamePadTriggers r) => l.Left == r.Left && l.Right == r.Right;
        public static bool operator !=(GamePadTriggers l, GamePadTriggers r) => !(l == r);
    }

    public partial struct GamePadState
    {
        internal bool connected;
        internal int packet;
        public GamePadState(GamePadThumbSticks thumbSticks, GamePadTriggers triggers, GamePadButtons buttons, GamePadDPad dPad)
        {
            ThumbSticks = thumbSticks; Triggers = triggers; Buttons = buttons; DPad = dPad; connected = true; packet = 0;
        }
        public GamePadState(Vector2 leftThumbStick, Vector2 rightThumbStick, float leftTrigger, float rightTrigger, params Buttons[] buttons)
        {
            Buttons all = 0;
            if (buttons != null) foreach (var b in buttons) all |= b;
            ThumbSticks = new GamePadThumbSticks(leftThumbStick, rightThumbStick);
            Triggers = new GamePadTriggers(leftTrigger, rightTrigger);
            Buttons = new GamePadButtons(all);
            DPad = new GamePadDPad((all & Input.Buttons.DPadUp) != 0 ? ButtonState.Pressed : 0, (all & Input.Buttons.DPadDown) != 0 ? ButtonState.Pressed : 0,
                                   (all & Input.Buttons.DPadLeft) != 0 ? ButtonState.Pressed : 0, (all & Input.Buttons.DPadRight) != 0 ? ButtonState.Pressed : 0);
            connected = true; packet = 0;
        }
        public GamePadButtons Buttons { get; }
        public GamePadDPad DPad { get; }
        public bool IsConnected => connected;
        public int PacketNumber => packet;
        public GamePadThumbSticks ThumbSticks { get; }
        public GamePadTriggers Triggers { get; }
        Buttons All()
        {
            var b = Buttons.buttons;
            const float t = 0.5f;
            if (ThumbSticks.Left.X < -t) b |= Input.Buttons.LeftThumbstickLeft;
            if (ThumbSticks.Left.X > t) b |= Input.Buttons.LeftThumbstickRight;
            if (ThumbSticks.Left.Y < -t) b |= Input.Buttons.LeftThumbstickDown;
            if (ThumbSticks.Left.Y > t) b |= Input.Buttons.LeftThumbstickUp;
            if (ThumbSticks.Right.X < -t) b |= Input.Buttons.RightThumbstickLeft;
            if (ThumbSticks.Right.X > t) b |= Input.Buttons.RightThumbstickRight;
            if (ThumbSticks.Right.Y < -t) b |= Input.Buttons.RightThumbstickDown;
            if (ThumbSticks.Right.Y > t) b |= Input.Buttons.RightThumbstickUp;
            if (Triggers.Left > t) b |= Input.Buttons.LeftTrigger;
            if (Triggers.Right > t) b |= Input.Buttons.RightTrigger;
            return b;
        }
        public bool IsButtonDown(Buttons button) => (All() & button) == button;
        public bool IsButtonUp(Buttons button) => (All() & button) != button;
        public override bool Equals(object obj) => obj is GamePadState s && this == s;
        public override int GetHashCode() => HashCode.Combine(Buttons, ThumbSticks, Triggers, connected);
        public override string ToString() => $"{{IsConnected:{IsConnected} Buttons:{Buttons} ThumbSticks:{ThumbSticks} Triggers:{Triggers}}}";
        public static bool operator ==(GamePadState l, GamePadState r)
            => l.connected == r.connected && l.Buttons == r.Buttons && l.ThumbSticks == r.ThumbSticks && l.Triggers == r.Triggers;
        public static bool operator !=(GamePadState l, GamePadState r) => !(l == r);
    }

    /* a phone game wants touches: a controller's right stick moves a pointer and A touches the screen with it,
     * so touch-only games can be played with a controller too */
    internal static class ControllerTouch
    {
        static Vector2 cursor = new Vector2(-1, -1);
        static bool touching, active;
        const int Id = 900;
        public static void Update(Buttons buttons, Vector2 left, Vector2 right, float lt, float rt)
        {
            var size = Graphics.GraphicsDevice.Current?.PresentationParameters.Bounds ?? new Rectangle(0, 0, 800, 480);
            if (cursor.X < 0) cursor = new Vector2(size.Width / 2f, size.Height / 2f);
            var move = right.LengthSquared() > 0.04f ? right : Vector2.Zero;
            if (move != Vector2.Zero) active = true;
            cursor += new Vector2(move.X, -move.Y) * 12f;
            cursor = Vector2.Clamp(cursor, Vector2.Zero, new Vector2(size.Width - 1, size.Height - 1));
            bool down = (buttons & Buttons.A) != 0 || rt > 0.5f;
            if (!active && !down) return;
            active = true;
            if (down && !touching) TouchPanel.AddBackBufferEvent(Id, TouchLocationState.Pressed, cursor);
            else if (down && move != Vector2.Zero) TouchPanel.AddBackBufferEvent(Id, TouchLocationState.Moved, cursor);
            else if (!down && touching) TouchPanel.AddBackBufferEvent(Id, TouchLocationState.Released, cursor);
            touching = down;
        }
    }
}
