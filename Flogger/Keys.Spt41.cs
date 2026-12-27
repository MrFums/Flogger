using BepInEx.Configuration;

namespace Flogger
{
    // Unity's own Input works on SPT 4.1, so BepInEx's check does.
    internal static class Keys
    {
        internal static bool IsPressed(KeyboardShortcut shortcut)
        {
            return shortcut.IsPressed();
        }
    }
}
