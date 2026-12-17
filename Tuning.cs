namespace Qlz;

/// <summary>
/// Drink balance, owned by the build so a deployed DLL carries each drink and its numbers together.
/// config.yml exposes only operational settings (see <see cref="OperationalConfig"/>).
/// </summary>
internal static class Tuning
{
    // Durations in seconds.
    internal const float QiaoLeZiDuration = 120f;
    internal const float QiaoLeZiCardiacDuration = 6f;
    internal const float SixtySevenDuration = 67f;
    internal const float AheadDuration = 120f;
    internal const float AheadBacklashDuration = 60f;
    internal const float VodkaDuration = 240f;
    internal const float CompoundVDuration = 15f;
    internal const float CompoundVBacklashDuration = 30f;
    // The meteor explodes at MeteorDuration or after the holder stays still for MeteorStillSeconds, whichever is first.
    internal const float MeteorDuration = 20f;
    internal const float MeteorStillSeconds = 0.1f;
    internal const float JiahaoDuration = 90f;
    // How long a success lends the Jiahao plugin's weaker abilities; 0 would skip the loan and use the fallback effects.
    internal const float JiahaoAbilitiesDuration = 90f;

    // Probability after the drink is selected, 0-100 percent.
    internal const float QiaoLeZiCardiacChancePercent = 50f;
    internal const float JiahaoSuccessChancePercent = 10f;

    // MovementBoost intensity is the bonus movement speed in percent (native range 0-255).
    internal const byte QiaoLeZiSpeedBoostPercent = 100;
    internal const byte AheadSpeedBoostPercent = 20;
    internal const byte CompoundVSpeedBoostPercent = 255;
    internal const byte MeteorSpeedBoostPercent = 150;

    internal const float AheadFirearmDamageBonusPercent = 5f;
    internal const byte AheadBacklashSlownessPercent = 20;
    // Share of the original maximum HP kept during Ahead's backlash.
    internal const float AheadBacklashMaxHealthPercent = 80f;
    internal const byte CompoundVBacklashSlowness = 50;
    internal const byte VodkaSlownessPercent = 10;
    // Native DamageReduction counts 0.5% steps, so this must be a multiple of 0.5.
    internal const float VodkaDamageReductionPercent = 7.5f;
}

/// <summary>
/// Drop chance of each drink in the regular lottery, in percent with at most two decimals; they must total 100.
/// Sunshine stays at 0 and, when raised, gives a native SCP-207 bottle if ReinforcementsSystem or Daybreak is unavailable.
/// </summary>
internal sealed class DrinkOdds
{
    public double Scp207ChancePercent { get; set; } = 12.5;
    public double SunshineChancePercent { get; set; } = 0;
    public double AheadChancePercent { get; set; } = 12.5;
    public double QiaoLeZiChancePercent { get; set; } = 12.5;
    public double SixtySevenChancePercent { get; set; } = 12.5;
    public double VodkaChancePercent { get; set; } = 12.5;
    public double CompoundVChancePercent { get; set; } = 12.5;
    public double MeteorChancePercent { get; set; } = 12.5;
    public double JiahaoChancePercent { get; set; } = 12.5;
}
