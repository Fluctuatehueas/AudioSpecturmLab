using WallPaperAudioProcessing.Core.Dsp;
using WallPaperAudioProcessing.Model.Records;

namespace WallPaperAudioProcessing.Rhythm;

/// <summary>
/// 内部采样抽象：把「某个播放时刻的三轴变换」这件事收成一个方法。
///
/// <para>
/// 单独抽出来的理由有两个：
/// 一是让 <see cref="RhythmSession"/> 只负责事件状态机，不关心三个映射器怎么拼；
/// 二是测试事件逻辑时可以换成假实现，不必真的准备音频数据。
/// </para>
///
/// <para>
/// 故意是 internal：这是机制，不是给调用方用的契约。
/// </para>
/// </summary>
internal interface IRhythmSampler
{
    /// <summary>覆盖时长（秒）。0 表示未知。</summary>
    double Duration { get; }

    /// <summary>取某个时刻的三轴变换。</summary>
    /// <param name="seconds">播放时间（秒）。</param>
    /// <returns>合成后的变换。</returns>
    VisualTransform Map(double seconds);
}

/// <summary>
/// 三个映射器各管一根轴，这里把它们的输出合成一个 <see cref="VisualTransform"/>。
/// </summary>
internal sealed class ThreeAxisSampler : IRhythmSampler
{
    private readonly TransformMapper _scaleMapper;
    private readonly TransformMapper _offsetMapper;
    private readonly TransformMapper _rotationMapper;

    /// <summary>创建采样器。</summary>
    /// <param name="scaleMapper">缩放映射器。</param>
    /// <param name="offsetMapper">位移映射器（X / Y 都可能启用）。</param>
    /// <param name="rotationMapper">旋转映射器。</param>
    /// <param name="duration">覆盖时长（秒）。</param>
    public ThreeAxisSampler(
        TransformMapper scaleMapper,
        TransformMapper offsetMapper,
        TransformMapper rotationMapper,
        double duration)
    {
        ArgumentNullException.ThrowIfNull(scaleMapper);
        ArgumentNullException.ThrowIfNull(offsetMapper);
        ArgumentNullException.ThrowIfNull(rotationMapper);

        _scaleMapper = scaleMapper;
        _offsetMapper = offsetMapper;
        _rotationMapper = rotationMapper;
        Duration = duration;
    }

    /// <inheritdoc />
    public double Duration { get; }

    /// <inheritdoc />
    public VisualTransform Map(double seconds)
    {
        VisualTransform scale = _scaleMapper.Map(seconds);
        VisualTransform offset = _offsetMapper.Map(seconds);
        VisualTransform rotation = _rotationMapper.Map(seconds);

        return new VisualTransform(
            scale.Scale,
            offset.OffsetX,
            offset.OffsetY,
            rotation.RotationDegrees);
    }
}
