using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;

namespace Qlz;

public sealed class Config
{
    // At the top of the road from the Surface spawn, its back to the garage pavement kerb and facing down the road at
    // arriving squads, beside the Minecraft chest and north of every vehicle lane.
    internal static readonly Vector3 SpawnRoadPosition = new(-20.75f, 297.3f, -29.84f);
    internal static readonly Vector3 SpawnRoadRotation = new(0f, 0f, 0f);

    [Description("是否启用插件。")]
    public bool IsEnabled { get; set; } = true;

    [Description("SCP-294 饮料机坐标，生成时贴合下方地面。")]
    public Vector3 MachinePosition { get; set; } = SpawnRoadPosition;

    [Description("SCP-294 饮料机的旋转，正面朝局部负 Z。")]
    public Vector3 MachineRotation { get; set; } = SpawnRoadRotation;

    [Description("SCP-294 模型大小，10 为默认约 2.2 米高，按比例缩放。")]
    public float MachineScale { get; set; } = 10f;

    [Description("Cabinet music hearing radius in metres, clamped to 1-100.")]
    public float MachineMusicRadius { get; set; } = 10f;

    [Description("Cabinet music volume, clamped to 0-2; 0 disables the stream.")]
    public float MachineMusicVolume { get; set; } = 1f;

    [Description("玩家与饮料机交互的个人冷却秒数。")]
    public float PersonalCooldown { get; set; } = 2f;

    [Description("ReinforcementsSystem force ids that may not use the machine, mapped to the refusal hint shown to them.")]
    public Dictionary<string, string> BlockedReinforcementForces { get; set; } = new()
    {
        ["tau9"] = "<color=#2AA6FF><b>认知/现实屏蔽生效</b></color>\n<color=#EAF6FF>你的模因植入与现实锚定装置屏蔽了 SCP-294 的异常效应，饮料机对你毫无反应 嘻嘻~</color>",
    };

    [Description("是否在每轮开始时自动生成饮料机。")]
    public bool SpawnOnRoundStart { get; set; } = true;

    [Description("回合开始后自动生成 SCP-294? 的延迟秒数。")]
    public float SpawnDelay { get; set; } = 60f;

    [Description("饮料机出现时的顶部公告秒数。设为 0 关闭。")]
    public ushort SpawnBroadcastDuration { get; set; } = 4;

    [Description("巧乐兹成功时的移速效果持续时间。")]
    public float QiaoLeZiDuration { get; set; } = 120f;

    [Description("巧乐兹负面分支的心脏骤停持续秒数。")]
    public float QiaoLeZiCardiacDuration { get; set; } = 6f;

    [Description("Drink drop percentages: two decimal places, all nine must total 100; 0 disables a result.")]
    public double Scp207ChancePercent { get; set; } = 12.5;
    [Description("Sunshine share of the regular nine-drink lottery. If ReinforcementsSystem is unavailable or Daybreak is disabled, dispense native SCP-207 instead.")]
    public double SunshineChancePercent { get; set; } = 0;
    public double AheadChancePercent { get; set; } = 12.5;
    public double QiaoLeZiChancePercent { get; set; } = 12.5;
    public double SixtySevenChancePercent { get; set; } = 12.5;
    public double VodkaChancePercent { get; set; } = 12.5;
    public double CompoundVChancePercent { get; set; } = 12.5;
    public double MeteorChancePercent { get; set; } = 12.5;
    public double JiahaoChancePercent { get; set; } = 12.5;

    [Description("QiaoLeZi's cardiac-arrest probability after that drink is selected, 0-100 percent.")]
    public float QiaoLeZiCardiacChancePercent { get; set; } = 50;
    [Description("Jiahao's successful possession probability after that drink is selected, 0-100 percent.")]
    public float JiahaoSuccessChancePercent { get; set; } = 10;

    [Description("Native MovementBoost intensity: bonus movement speed percent, 0-255.")]
    public byte QiaoLeZiSpeedBoostPercent { get; set; } = 100;
    public byte AheadSpeedBoostPercent { get; set; } = 20;
    public byte CompoundVSpeedBoostPercent { get; set; } = 255;
    public byte MeteorSpeedBoostPercent { get; set; } = 150;
    [Description("Ahead's firearm damage bonus percent, clamped to 0-1000.")]
    public float AheadFirearmDamageBonusPercent { get; set; } = 5;
    [Description("Ahead's backlash slowness percent, clamped to 0-100.")]
    public byte AheadBacklashSlownessPercent { get; set; } = 20;
    [Description("Maximum HP retained during Ahead backlash, clamped to 1-100 percent.")]
    public float AheadBacklashMaxHealthPercent { get; set; } = 80;
    [Description("Vodka's slowness percent, clamped to 0-100.")]
    public byte VodkaSlownessPercent { get; set; } = 10;
    [Description("Vodka's actual damage reduction percent, clamped to 0-100 and rounded to native 0.5% steps.")]
    public float VodkaDamageReductionPercent { get; set; } = 7.5f;

    [Description("67 饮料的效果持续时间。")]
    public float SixtySevenDuration { get; set; } = 67f;

    [Description("遥遥领先主效果持续时间。")]
    public float AheadDuration { get; set; } = 120f;

    [Description("遥遥领先主效果结束后的反噬持续秒数。")]
    public float AheadBacklashDuration { get; set; } = 60f;

    [Description("伏特加效果持续时间。")]
    public float VodkaDuration { get; set; } = 240f;

    [Description("Compound V's positive movement effect duration, in seconds.")]
    public float CompoundVDuration { get; set; } = 15f;

    [Description("5号化合物的反噬持续秒数。")]
    public float CompoundVBacklashDuration { get; set; } = 30f;

    [Description("5号化合物反噬的缓慢强度，百分比。")]
    public byte CompoundVBacklashSlowness { get; set; } = 50;

    [Description("美味流星飞行至自爆的秒数。")]
    public float MeteorDuration { get; set; } = 20f;

    [Description("美味流星连续静止超过此秒数即自爆。")]
    public float MeteorStillSeconds { get; set; } = 0.1f;

    [Description("嘉豪附体效果持续秒数。")]
    public float JiahaoDuration { get; set; } = 90f;

    [Description("嘉豪附体成功时，借给玩家嘉豪插件弱化版三项技能与被动的秒数；0 关闭。需要安装 Jiahao 插件。")]
    public float JiahaoAbilitiesDuration { get; set; } = 90f;

    [Description("嘉豪 OGG BGM 路径。优先使用 DLL 旁的 jh.ogg，缺失时使用内嵌音乐；也可填自定义 OGG 绝对路径。")]
    public string JiahaoMusicPath { get; set; } = "jh.ogg";

    [Description("嘉豪 BGM 的最大听觉半径，米。")]
    public float JiahaoMusicRadius { get; set; } = 10f;

    [Description("嘉豪 BGM 音量。")]
    public float JiahaoMusicVolume { get; set; } = 1f;

    [Description("领取、使用和结束文案显示秒数，到期自动移除。")]
    public float HintMessageDuration { get; set; } = 6f;

    [Description("手持饮料介绍起始纵坐标，向下排列名称和梗文案。")]
    public float ItemHintY { get; set; } = 790f;
}
