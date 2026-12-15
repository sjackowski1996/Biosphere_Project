using System;

namespace Biosphere.Sim;

public enum DayPhase
{
    Dawn,
    Day,
    Dusk,
    Night,
}

/// <summary>
/// Time of day as a 0..1 fraction. Phase shares follow the design doc:
/// dawn 10%, day 50%, dusk 10%, night 30%.
/// </summary>
public sealed class DayCycle
{
    public float DawnShare = 0.10f, DayShare = 0.50f, DuskShare = 0.10f;
    public float DayLengthSeconds;
    public int Day = 1;
    public float TimeOfDay; // 0..1

    public DayCycle(float dayLengthSeconds, float startTime)
    {
        DayLengthSeconds = dayLengthSeconds;
        TimeOfDay = startTime;
    }

    public float DayStart => DawnShare;
    public float DuskStart => DawnShare + DayShare;
    public float NightStart => DawnShare + DayShare + DuskShare;

    public DayPhase Phase =>
        TimeOfDay < DayStart ? DayPhase.Dawn :
        TimeOfDay < DuskStart ? DayPhase.Day :
        TimeOfDay < NightStart ? DayPhase.Dusk : DayPhase.Night;

    /// <summary>Advances time. Returns true when a new day started.</summary>
    public bool Advance(float dt)
    {
        TimeOfDay += dt / DayLengthSeconds;
        if (TimeOfDay >= 1f)
        {
            TimeOfDay -= 1f;
            Day++;
            return true;
        }
        return false;
    }

    /// <summary>0 at night, 1 at full day, ramps through dawn and dusk.</summary>
    public float Daylight => Phase switch
    {
        DayPhase.Dawn => TimeOfDay / DawnShare,
        DayPhase.Day => 1f,
        DayPhase.Dusk => 1f - (TimeOfDay - DuskStart) / DuskShare,
        _ => 0f,
    };

    /// <summary>Seconds of game time until the next night starts.</summary>
    public float SecondsUntilNight
    {
        get
        {
            float f = NightStart - TimeOfDay;
            if (f < 0) f += 1f;
            return f * DayLengthSeconds;
        }
    }

    /// <summary>Clock string with 06:00 at dawn, like a 24 hour day.</summary>
    public string Clock
    {
        get
        {
            float hours = (TimeOfDay * 24f + 5f) % 24f;
            int h = (int)hours, m = (int)((hours - h) * 60f);
            return $"{h:00}:{m:00}";
        }
    }
}
