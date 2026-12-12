using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Anatomy
{
    /// <summary>Keys this app binds. Named by intent so the mapping below is the only
    /// place a backend-specific key code appears.</summary>
    public enum DeskKey
    {
        Left, Right, Up, Down,
        R, L, C, X, E, F, Space, Tab, P,
    }

    /// <summary>
    /// Keyboard fallbacks that work whichever input backend the project is set to.
    ///
    /// This project runs the Input System package, and the legacy
    /// <see cref="UnityEngine.Input"/> class throws an InvalidOperationException the
    /// moment it is touched under that setting - once per frame, from Update, which
    /// buries the console and stops everything after it in the same method. The
    /// compile-time switch keeps the desktop shortcuts working either way.
    ///
    /// These are not a convenience. There is no headset preview on the build machine,
    /// so play mode in the editor is the only place this app can be driven before an
    /// APK exists - and with every control bound to a physical controller button, an
    /// editor session could do nothing at all. Every controller gesture that changes
    /// state has a key here for that reason.
    /// </summary>
    public static class DeskKeys
    {
        /// <summary>Digit 1-9 pressed this frame. <paramref name="index"/> is zero-based.</summary>
        public static bool DigitPressed(int index)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null || index < 0 || index > 8) return false;
            return kb[Key.Digit1 + index].wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Alpha1 + index);
#endif
        }

        public static bool EnterPressed()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            return kb != null && kb.enterKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Return);
#endif
        }

        public static bool EscapeHeld()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            return kb != null && kb.escapeKey.isPressed;
#else
            return Input.GetKey(KeyCode.Escape);
#endif
        }

        public static bool Pressed(DeskKey key)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            return kb != null && kb[Map(key)].wasPressedThisFrame;
#else
            return Input.GetKeyDown(Legacy(key));
#endif
        }

        public static bool Held(DeskKey key)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            return kb != null && kb[Map(key)].isPressed;
#else
            return Input.GetKey(Legacy(key));
#endif
        }

        /// <summary>
        /// Arrow keys as a thumbstick, so the same code path drives both. Shift-Up /
        /// Shift-Down stands in for the left stick, which is what scales.
        /// </summary>
        public static Vector2 Arrows()
        {
            var v = new Vector2(
                (Held(DeskKey.Right) ? 1f : 0f) - (Held(DeskKey.Left) ? 1f : 0f),
                (Held(DeskKey.Up) ? 1f : 0f) - (Held(DeskKey.Down) ? 1f : 0f));
            return v;
        }

        public static bool ShiftHeld()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            return kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
#else
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#endif
        }

#if ENABLE_INPUT_SYSTEM
        static Key Map(DeskKey key) => key switch
        {
            DeskKey.Left => Key.LeftArrow,
            DeskKey.Right => Key.RightArrow,
            DeskKey.Up => Key.UpArrow,
            DeskKey.Down => Key.DownArrow,
            DeskKey.R => Key.R,
            DeskKey.L => Key.L,
            DeskKey.C => Key.C,
            DeskKey.X => Key.X,
            DeskKey.E => Key.E,
            DeskKey.F => Key.F,
            DeskKey.Space => Key.Space,
            DeskKey.P => Key.P,
            _ => Key.Tab,
        };
#else
        static KeyCode Legacy(DeskKey key) => key switch
        {
            DeskKey.Left => KeyCode.LeftArrow,
            DeskKey.Right => KeyCode.RightArrow,
            DeskKey.Up => KeyCode.UpArrow,
            DeskKey.Down => KeyCode.DownArrow,
            DeskKey.R => KeyCode.R,
            DeskKey.L => KeyCode.L,
            DeskKey.C => KeyCode.C,
            DeskKey.X => KeyCode.X,
            DeskKey.E => KeyCode.E,
            DeskKey.F => KeyCode.F,
            DeskKey.Space => KeyCode.Space,
            DeskKey.P => KeyCode.P,
            _ => KeyCode.Tab,
        };
#endif
    }
}
