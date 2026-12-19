using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Configuration;
using UnityEngine;

namespace Flogger
{
    // The Quick sell key, read from Windows itself. SPT 5.0's game is IL2CPP, and Unity's legacy Input is one
    // of the engine parts it may not have kept (BepInEx's UnityInput goes through it): Windows always knows. Only while
    // the game's own window is in front, so a key held in another window never sells anything.
    internal static class Keys
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        private static readonly uint Us = (uint)Process.GetCurrentProcess().Id;

        // what each key was at the last look, so a key is "down" once, the frame it's pressed
        private static readonly Dictionary<KeyCode, bool> Was = new Dictionary<KeyCode, bool>();
        private static int _frame = -1;
        private static bool _front;

        // the game's window is the one in front (asked once a frame)
        private static bool Front()
        {
            var frame = Time.frameCount;
            if (frame != _frame)
            {
                _frame = frame;
                try
                {
                    var window = GetForegroundWindow();
                    _front = window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 && process == Us;
                }
                catch (Exception)
                {
                    _front = false;
                }
            }

            return _front;
        }

        internal static bool Held(KeyCode key)
        {
            var vk = Vk(key);
            return vk != 0 && Front() && (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        // pressed since the last time it was asked about (asked every frame: the frame it went down)
        internal static bool Down(KeyCode key)
        {
            var now = Held(key);
            Was.TryGetValue(key, out var before);
            Was[key] = now;
            return now && !before;
        }

        // a BepInEx shortcut pressed this frame: its key went down with all of its other keys held (as its IsDown, which
        // asks Unity's Input)
        internal static bool Pressed(KeyboardShortcut shortcut)
        {
            if (shortcut.MainKey == KeyCode.None || !Down(shortcut.MainKey))
            {
                return false;
            }

            foreach (var held in shortcut.Modifiers)
            {
                if (!Held(held))
                {
                    return false;
                }
            }

            return true;
        }

        // a BepInEx shortcut held right now: its key and all of its other keys (as its IsPressed, which asks Unity's Input)
        internal static bool IsPressed(KeyboardShortcut shortcut)
        {
            if (shortcut.MainKey == KeyCode.None || !Held(shortcut.MainKey))
            {
                return false;
            }

            foreach (var held in shortcut.Modifiers)
            {
                if (!Held(held))
                {
                    return false;
                }
            }

            return true;
        }

        // Unity's key, as Windows numbers it (0: none that Windows has)
        private static int Vk(KeyCode key)
        {
            if (key >= KeyCode.A && key <= KeyCode.Z)
            {
                return 'A' + (key - KeyCode.A);
            }

            if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9)
            {
                return '0' + (key - KeyCode.Alpha0);
            }

            if (key >= KeyCode.Keypad0 && key <= KeyCode.Keypad9)
            {
                return 0x60 + (key - KeyCode.Keypad0);
            }

            if (key >= KeyCode.F1 && key <= KeyCode.F15)
            {
                return 0x70 + (key - KeyCode.F1);
            }

            switch (key)
            {
                case KeyCode.LeftShift: return 0xA0;
                case KeyCode.RightShift: return 0xA1;
                case KeyCode.LeftControl: return 0xA2;
                case KeyCode.RightControl: return 0xA3;
                case KeyCode.LeftAlt: return 0xA4;
                case KeyCode.RightAlt: return 0xA5;
                case KeyCode.LeftWindows: return 0x5B;
                case KeyCode.RightWindows: return 0x5C;
                case KeyCode.Space: return 0x20;
                case KeyCode.Return: return 0x0D;
                case KeyCode.KeypadEnter: return 0x0D;
                case KeyCode.Escape: return 0x1B;
                case KeyCode.Tab: return 0x09;
                case KeyCode.Backspace: return 0x08;
                case KeyCode.Insert: return 0x2D;
                case KeyCode.Delete: return 0x2E;
                case KeyCode.Home: return 0x24;
                case KeyCode.End: return 0x23;
                case KeyCode.PageUp: return 0x21;
                case KeyCode.PageDown: return 0x22;
                case KeyCode.UpArrow: return 0x26;
                case KeyCode.DownArrow: return 0x28;
                case KeyCode.LeftArrow: return 0x25;
                case KeyCode.RightArrow: return 0x27;
                case KeyCode.KeypadPlus: return 0x6B;
                case KeyCode.KeypadMinus: return 0x6D;
                case KeyCode.KeypadMultiply: return 0x6A;
                case KeyCode.KeypadDivide: return 0x6F;
                case KeyCode.KeypadPeriod: return 0x6E;
                case KeyCode.Semicolon: return 0xBA;
                case KeyCode.Equals: return 0xBB;
                case KeyCode.Comma: return 0xBC;
                case KeyCode.Minus: return 0xBD;
                case KeyCode.Period: return 0xBE;
                case KeyCode.Slash: return 0xBF;
                case KeyCode.BackQuote: return 0xC0;
                case KeyCode.LeftBracket: return 0xDB;
                case KeyCode.Backslash: return 0xDC;
                case KeyCode.RightBracket: return 0xDD;
                case KeyCode.Quote: return 0xDE;
                case KeyCode.Pause: return 0x13;
                case KeyCode.ScrollLock: return 0x91;
                case KeyCode.Mouse2: return 0x04;
                case KeyCode.Mouse3: return 0x05;
                case KeyCode.Mouse4: return 0x06;
                default: return 0;
            }
        }
    }
}
