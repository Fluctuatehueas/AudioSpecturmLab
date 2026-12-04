using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Rhythm;

namespace WallPaperAudioProcessing.Core;

/// <summary>
/// 面向调参的轴配置静态函数。
///
/// <para>
/// 🎯 只开放 <see cref="AxisMapping"/> 上这五个「可调白名单」参数：
/// <see cref="AxisMapping.Amplitude"/>、<see cref="AxisMapping.Neutral"/>、
/// <see cref="AxisMapping.DeadZone"/>、<see cref="AxisMapping.Min"/>、
/// <see cref="AxisMapping.Max"/>。
/// 这些是调观感时最常改的量；<c>BandIndex</c>、<c>Mode</c>、<c>ReferenceRate</c>
/// 之类保持显式构造，避免快捷接口把映射改得不自知。
/// </para>
///
/// <para>
/// ⚠ <see cref="AxisMapping"/> 和 <see cref="TransformMappingOptions"/> 都是不可变记录，
/// 这些函数<b>返回新对象</b>，不会修改传入的实例。可以放心链式使用：
/// </para>
///
/// <code>
/// var mapping = AudioProcessCore.ConfigureAxis(
///     TransformMappingOptions.ForBandCount(3),
///     RhythmAxis.Scale,
///     amplitude: 0.28f,
///     deadZone: 0.03f,
///     max: 1.45f);
///
/// mapping = AudioProcessCore.SetAxisRange(
///     mapping, RhythmAxis.OffsetX, -0.08f, 0.08f);
///
/// processor.Open(path, mappingOptions: mapping);
/// </code>
///
/// <para>
/// 这些函数是纯工厂，不依赖引擎是否初始化，也不会改动当前正在播放的会话。
/// 要让新参数生效，把返回的配置传给 <c>AudioProcessor.Open</c>（重新打开音频）。
/// </para>
///
/// <para>
/// ⚠ 缩放轴的 <c>Min</c> 默认是 1.0，这是有意的：全屏壁纸缩到 1 以下会露出画布边缘。
/// 这里的白名单允许你改，但改之前想清楚这个后果。
/// </para>
/// </summary>
public sealed partial class AudioProcessCore
{
    /// <summary>
    /// 快捷修改一个轴的五个白名单参数；传 null 的项保持原值。
    /// </summary>
    /// <param name="axis">要修改的轴配置，通常是 <see cref="AxisMapping.ForScale"/> 等预设。</param>
    /// <param name="amplitude">满量程幅度；必须是非负有限数。</param>
    /// <param name="neutral">静息输出值；必须是有限数。</param>
    /// <param name="deadZone">软死区，[0, 1)。</param>
    /// <param name="min">输出下限；允许 ±∞，但不能是 NaN。</param>
    /// <param name="max">输出上限；允许 ±∞，但不能是 NaN，且不能小于 <paramref name="min"/>。</param>
    /// <returns>修改后的新轴配置。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="axis"/> 为 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException">某个数值超出允许范围。</exception>
    /// <exception cref="ArgumentException"><paramref name="max"/> 小于 <paramref name="min"/>。</exception>
    public static AxisMapping ConfigureAxis(
        AxisMapping axis,
        float? amplitude = null,
        float? neutral = null,
        float? deadZone = null,
        float? min = null,
        float? max = null)
    {
        ArgumentNullException.ThrowIfNull(axis);

        float resolvedAmplitude = amplitude ?? axis.Amplitude;
        float resolvedNeutral = neutral ?? axis.Neutral;
        float resolvedDeadZone = deadZone ?? axis.DeadZone;
        float resolvedMin = min ?? axis.Min;
        float resolvedMax = max ?? axis.Max;

        ValidateAxisValues(
            resolvedAmplitude,
            resolvedNeutral,
            resolvedDeadZone,
            resolvedMin,
            resolvedMax);

        return axis with
        {
            Amplitude = resolvedAmplitude,
            Neutral = resolvedNeutral,
            DeadZone = resolvedDeadZone,
            Min = resolvedMin,
            Max = resolvedMax,
        };
    }

    /// <summary>快捷设置幅度。等价于 <c>ConfigureAxis(axis, amplitude: value)</c>。</summary>
    /// <param name="axis">轴配置。</param>
    /// <param name="amplitude">非负有限数。</param>
    /// <returns>新轴配置。</returns>
    public static AxisMapping SetAxisAmplitude(AxisMapping axis, float amplitude)
        => ConfigureAxis(axis, amplitude: amplitude);

    /// <summary>快捷设置静息值。等价于 <c>ConfigureAxis(axis, neutral: value)</c>。</summary>
    /// <param name="axis">轴配置。</param>
    /// <param name="neutral">静息输出值。</param>
    /// <returns>新轴配置。</returns>
    public static AxisMapping SetAxisNeutral(AxisMapping axis, float neutral)
        => ConfigureAxis(axis, neutral: neutral);

    /// <summary>快捷设置软死区。等价于 <c>ConfigureAxis(axis, deadZone: value)</c>。</summary>
    /// <param name="axis">轴配置。</param>
    /// <param name="deadZone">[0, 1) 内的值。</param>
    /// <returns>新轴配置。</returns>
    public static AxisMapping SetAxisDeadZone(AxisMapping axis, float deadZone)
        => ConfigureAxis(axis, deadZone: deadZone);

    /// <summary>快捷设置输出上下限。等价于 <c>ConfigureAxis(axis, min:, max:)</c>。</summary>
    /// <param name="axis">轴配置。</param>
    /// <param name="min">输出下限。</param>
    /// <param name="max">输出上限，不能小于下限。</param>
    /// <returns>新轴配置。</returns>
    public static AxisMapping SetAxisRange(AxisMapping axis, float min, float max)
        => ConfigureAxis(axis, min: min, max: max);

    /// <summary>
    /// 读取完整映射里某一根轴的当前配置，方便「先读再改」。
    /// </summary>
    /// <param name="mapping">完整三轴映射。</param>
    /// <param name="axis">要读取的轴。</param>
    /// <returns>该轴的配置。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="mapping"/> 为 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="axis"/> 不是已知的轴。</exception>
    public static AxisMapping GetAxis(TransformMappingOptions mapping, RhythmAxis axis)
    {
        ArgumentNullException.ThrowIfNull(mapping);

        return axis switch
        {
            RhythmAxis.Scale => mapping.Scale,
            RhythmAxis.OffsetX => mapping.OffsetX,
            RhythmAxis.OffsetY => mapping.OffsetY,
            RhythmAxis.Rotation => mapping.Rotation,
            _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "未知的律动轴。"),
        };
    }

    /// <summary>
    /// 把完整映射里的某一根轴替换掉。
    ///
    /// <para>
    /// 这是给已经构造好的 <see cref="AxisMapping"/> 用的底层替换；
    /// 只改白名单参数请优先用 <see cref="ConfigureAxis(TransformMappingOptions, RhythmAxis, float?, float?, float?, float?, float?)"/>。
    /// </para>
    /// </summary>
    /// <param name="mapping">完整三轴映射。</param>
    /// <param name="axis">要替换的轴。</param>
    /// <param name="axisMapping">新的轴配置。</param>
    /// <returns>替换后的新映射。</returns>
    /// <exception cref="ArgumentNullException">任一参数为 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="axis"/> 不是已知的轴。</exception>
    public static TransformMappingOptions SetAxis(
        TransformMappingOptions mapping,
        RhythmAxis axis,
        AxisMapping axisMapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(axisMapping);

        return axis switch
        {
            RhythmAxis.Scale => mapping with { Scale = axisMapping },
            RhythmAxis.OffsetX => mapping with { OffsetX = axisMapping },
            RhythmAxis.OffsetY => mapping with { OffsetY = axisMapping },
            RhythmAxis.Rotation => mapping with { Rotation = axisMapping },
            _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "未知的律动轴。"),
        };
    }

    /// <summary>
    /// 在完整映射上快捷修改某一根轴的五个白名单参数；传 null 的项保持原值。
    /// </summary>
    /// <param name="mapping">完整三轴映射。</param>
    /// <param name="axis">要修改的轴。</param>
    /// <param name="amplitude">满量程幅度；必须是非负有限数。</param>
    /// <param name="neutral">静息输出值；必须是有限数。</param>
    /// <param name="deadZone">软死区，[0, 1)。</param>
    /// <param name="min">输出下限；允许 ±∞，但不能是 NaN。</param>
    /// <param name="max">输出上限；允许 ±∞，但不能是 NaN，且不能小于 <paramref name="min"/>。</param>
    /// <returns>修改后的新映射。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="mapping"/> 为 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException">某个数值超出允许范围。</exception>
    /// <exception cref="ArgumentException"><paramref name="max"/> 小于 <paramref name="min"/>。</exception>
    public static TransformMappingOptions ConfigureAxis(
        TransformMappingOptions mapping,
        RhythmAxis axis,
        float? amplitude = null,
        float? neutral = null,
        float? deadZone = null,
        float? min = null,
        float? max = null)
    {
        ArgumentNullException.ThrowIfNull(mapping);

        AxisMapping current = GetAxis(mapping, axis);
        AxisMapping updated = ConfigureAxis(current, amplitude, neutral, deadZone, min, max);

        return SetAxis(mapping, axis, updated);
    }

    /// <summary>快捷设置完整映射中某一根轴的幅度。</summary>
    /// <param name="mapping">完整三轴映射。</param>
    /// <param name="axis">目标轴。</param>
    /// <param name="amplitude">非负有限数。</param>
    /// <returns>新映射。</returns>
    public static TransformMappingOptions SetAxisAmplitude(
        TransformMappingOptions mapping,
        RhythmAxis axis,
        float amplitude)
        => ConfigureAxis(mapping, axis, amplitude: amplitude);

    /// <summary>快捷设置完整映射中某一根轴的静息值。</summary>
    /// <param name="mapping">完整三轴映射。</param>
    /// <param name="axis">目标轴。</param>
    /// <param name="neutral">静息输出值。</param>
    /// <returns>新映射。</returns>
    public static TransformMappingOptions SetAxisNeutral(
        TransformMappingOptions mapping,
        RhythmAxis axis,
        float neutral)
        => ConfigureAxis(mapping, axis, neutral: neutral);

    /// <summary>快捷设置完整映射中某一根轴的软死区。</summary>
    /// <param name="mapping">完整三轴映射。</param>
    /// <param name="axis">目标轴。</param>
    /// <param name="deadZone">[0, 1) 内的值。</param>
    /// <returns>新映射。</returns>
    public static TransformMappingOptions SetAxisDeadZone(
        TransformMappingOptions mapping,
        RhythmAxis axis,
        float deadZone)
        => ConfigureAxis(mapping, axis, deadZone: deadZone);

    /// <summary>快捷设置完整映射中某一根轴的输出上下限。</summary>
    /// <param name="mapping">完整三轴映射。</param>
    /// <param name="axis">目标轴。</param>
    /// <param name="min">输出下限。</param>
    /// <param name="max">输出上限，不能小于下限。</param>
    /// <returns>新映射。</returns>
    public static TransformMappingOptions SetAxisRange(
        TransformMappingOptions mapping,
        RhythmAxis axis,
        float min,
        float max)
        => ConfigureAxis(mapping, axis, min: min, max: max);

    /// <summary>
    /// 用四根轴的配置直接拼出一份完整映射。
    /// </summary>
    /// <param name="scale">缩放轴。</param>
    /// <param name="offsetX">水平位移轴。</param>
    /// <param name="offsetY">垂直位移轴。</param>
    /// <param name="rotation">旋转轴。</param>
    /// <returns>完整三轴映射。</returns>
    /// <exception cref="ArgumentNullException">任一轴配置为 null。</exception>
    public static TransformMappingOptions CreateMapping(
        AxisMapping scale,
        AxisMapping offsetX,
        AxisMapping offsetY,
        AxisMapping rotation)
    {
        ArgumentNullException.ThrowIfNull(scale);
        ArgumentNullException.ThrowIfNull(offsetX);
        ArgumentNullException.ThrowIfNull(offsetY);
        ArgumentNullException.ThrowIfNull(rotation);

        return new TransformMappingOptions
        {
            Scale = scale,
            OffsetX = offsetX,
            OffsetY = offsetY,
            Rotation = rotation,
        };
    }

    private static void ValidateAxisValues(
        float amplitude,
        float neutral,
        float deadZone,
        float min,
        float max)
    {
        if (!float.IsFinite(amplitude) || amplitude < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amplitude), amplitude, "Amplitude 必须是非负有限数。");
        }

        if (!float.IsFinite(neutral))
        {
            throw new ArgumentOutOfRangeException(
                nameof(neutral), neutral, "Neutral 必须是有限数。");
        }

        if (!float.IsFinite(deadZone) || deadZone < 0 || deadZone >= 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(deadZone), deadZone, "DeadZone 必须落在 [0, 1) 内。");
        }

        if (float.IsNaN(min) || float.IsNaN(max))
        {
            throw new ArgumentOutOfRangeException(
                nameof(min), "Min / Max 不能是 NaN。");
        }

        if (max < min)
        {
            throw new ArgumentException(
                $"Max（{max}）不能小于 Min（{min}），夹取区间为空。", nameof(max));
        }
    }
}
