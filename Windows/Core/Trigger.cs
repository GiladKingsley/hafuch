namespace Hafuch;

/// <summary>What the user does to ask for a fix: taps a modifier, or presses keys of their own choice.</summary>
public enum Trigger { DoubleShift, DoubleCtrl, RightCtrl, Own }

public static class Triggers
{
    public const int LeftShift = 0xA0, RightShift = 0xA1, LeftCtrl = 0xA2, RightCtrl = 0xA3;

    /// Those that are taps.
    public static readonly Trigger[] Taps = [Trigger.DoubleShift, Trigger.DoubleCtrl, Trigger.RightCtrl];

    public static string Title(this Trigger trigger) => trigger switch { Trigger.DoubleShift => "Double-tap Shift", Trigger.DoubleCtrl => "Double-tap Ctrl", Trigger.RightCtrl => "Tap right Ctrl", _ => "" };

    internal static bool Uses(this Trigger trigger, int key) => trigger switch
    {
        Trigger.DoubleShift => key is LeftShift or RightShift,
        Trigger.DoubleCtrl => key is LeftCtrl or RightCtrl,
        Trigger.RightCtrl => key == RightCtrl,
        _ => false,
    };

    internal static int Times(this Trigger trigger) => trigger == Trigger.RightCtrl ? 1 : 2;
}

/// <summary>Recognises a modifier tapped on its own: pressed and released quickly with nothing else in between.</summary>
public sealed class TapDetector(Trigger trigger)
{
    Trigger trigger = trigger;
    double? pressedAt, releasedAt;
    int count;

    public Trigger Trigger { get => trigger; set { trigger = value; Interrupt(); } }

    /// Any other key or click means the modifier was being used for something.
    public void Interrupt() => (pressedAt, releasedAt, count) = (null, null, 0);

    /// Returns true when the gesture completes. Windows repeats a key that is held, so `down` may come many times.
    public bool Modifier(int key, bool down, bool othersHeld, double time)
    {
        if (!trigger.Uses(key) || othersHeld) { Interrupt(); return false; }
        if (down)
        {
            if (pressedAt != null) return false;
            if (releasedAt is double released && time - released > 0.3) count = 0;
            pressedAt = time;
            return false;
        }
        if (pressedAt is not double start || time - start >= 0.3) { Interrupt(); return false; }
        pressedAt = null;
        releasedAt = time;
        count++;
        if (count != trigger.Times()) return false;
        Interrupt();
        return true;
    }
}
