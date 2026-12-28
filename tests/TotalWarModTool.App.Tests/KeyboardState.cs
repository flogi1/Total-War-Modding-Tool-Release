using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TotalWarModTool.App.Tests;

/// <summary>
/// The keys that WPF takes for pressed on this thread. The real keyboard shows through in a test: a modifier that somebody holds while the
/// tests run changes what a raised key does. Call it right before the key is raised; the next real input sets the state again.
/// </summary>
internal static class KeyboardState
{
    public const byte LeftShift = 0xA0, LeftCtrl = 0xA2, LeftAlt = 0xA4;

    // Well above the time between two repeats of a held key (about 33 ms at the usual rate), because a repeat can come late.
    private static readonly TimeSpan RepeatWait = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// No key is pressed. A key that is really held comes back with its next repeat, so this waits for one and clears the state right after it:
    /// then there is time to raise a key.
    /// </summary>
    public static void Release()
    {
        Set(new byte[256]);
        var wait = Stopwatch.StartNew();
        while (wait.Elapsed < RepeatWait)
        {
            if (AnyKeyPressed())
            {
                Set(new byte[256]);
                return;
            }

            Thread.Sleep(1);
        }
    }

    /// <summary>Only this key is pressed, until the result is disposed.</summary>
    public static IDisposable Hold(byte virtualKey)
    {
        var keys = new byte[256];
        keys[virtualKey] = 0x80;
        Set(keys);
        return new Releaser();
    }

    private static void Set(byte[] keys)
    {
        TakeOverRealKeys();
        Assert.True(SetKeyboardState(keys), "The keyboard state could not be set.");
    }

    // Windows only notes for a thread that real keys have changed, and enters them at its next GetKeyState (GetKeyboardState does not do that).
    // SetKeyboardState leaves the note alone, so without this call the held key would replace the state that was just set.
    private static void TakeOverRealKeys() => GetKeyState(0);

    private static bool AnyKeyPressed()
    {
        TakeOverRealKeys();
        var keys = new byte[256];
        Assert.True(GetKeyboardState(keys), "The keyboard state could not be read.");
        return keys.Any(k => (k & 0x80) != 0);
    }

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState(byte[] keys);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] keys);

    private sealed class Releaser : IDisposable
    {
        public void Dispose() => Release();
    }
}
