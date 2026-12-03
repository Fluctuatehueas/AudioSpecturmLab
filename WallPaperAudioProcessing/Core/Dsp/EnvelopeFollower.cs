using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Model.Track;

namespace WallPaperAudioProcessing.Core.Dsp;

/// <summary>
/// 包络平滑：一阶 IIR 低通，支持非对称（attack 快 / release 慢）。
///
/// <para>
/// 核心公式：<c>y[n] = y[n-1] + α · (x[n] − y[n-1])</c>，
/// 其中 <c>α = 1 − exp(−1 / (τ · 帧率))</c>。
/// </para>
///
/// <para>
/// ⚠⚠ <b>本项目最容易出错的一处</b>：α 换算里的「频率」是<b>帧率</b>
/// （<c>采样率 / 帧移</c>），不是采样率。
/// </para>
/// <para>
/// 用采样率代进去会差几百倍。以 24 kHz、帧移 256（帧率 93.75 Hz）、τ = 30 ms 为例：
/// </para>
/// <code>
/// 正确（帧率 93.75）：  α = 1 − exp(−1/(0.03 × 93.75))  = 0.29922
/// 错误（采样率 24000）：α = 1 − exp(−1/(0.03 × 24000)) = 0.0013888
/// </code>
/// <para>
/// 差了 215 倍。包络慢到几乎不动，相机像在糖浆里游泳。
/// 所以本类的方法签名只接受 <c>frameRate</c> 这个命名，不接受 <c>sampleRate</c> ——
/// 让名字本身挡住误用。
/// </para>
///
/// <para>
/// 线程约定：方法本身无共享状态，可并发调用。但<b>单个输入序列的处理必须串行</b> ——
/// 平滑是递归的，第 n 个输出依赖第 n−1 个输出，无法按帧并行。
/// 与 FFT 相反：那里帧之间独立，这里帧之间强耦合。
/// </para>
/// </summary>
public static class EnvelopeFollower
{
    /// <summary>
    /// 时间常数换算成平滑系数。
    ///
    /// <para>
    /// <c>α = 1 − exp(−1 / (τ_seconds × frameRate))</c>
    /// </para>
    ///
    /// <para>
    /// 物理含义：一阶低通的阶跃响应在 τ 秒后到达目标的 63.2%。
    /// α 越大跟得越紧，α → 1 时完全跟随，α → 0 时几乎不动。
    /// </para>
    ///
    /// <para>
    /// ⚠ <paramref name="timeConstantMs"/> 是<b>毫秒</b>，<paramref name="frameRate"/> 是 <b>Hz</b>。
    /// 单位不统一是这个公式最隐蔽的坑 —— 传成秒会让 α 偏小 1000 倍，
    /// 传成采样率会让它偏小几百倍，两种错的表现都是「包络不动」，很难区分。
    /// </para>
    /// </summary>
    /// <param name="timeConstantMs">时间常数，单位毫秒。必须为正。</param>
    /// <param name="frameRate">包络更新频率（帧率），单位 Hz。必须为正。</param>
    /// <returns>平滑系数 α，范围为 (0, 1)。</returns>
    /// <exception cref="ArgumentOutOfRangeException">任一参数非正或非有限。</exception>
    public static double AlphaFromTimeConstant(double timeConstantMs, double frameRate)
    {
        if (!double.IsFinite(timeConstantMs) || timeConstantMs <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeConstantMs), timeConstantMs, "时间常数必须是正的有限数（单位：毫秒）。");
        }

        if (!double.IsFinite(frameRate) || frameRate <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frameRate), frameRate,
                "帧率必须是正的有限数（单位：Hz）。⚠ 是帧率不是采样率，用 采样率 / 帧移 算。");
        }

        double tauSeconds = timeConstantMs / 1000.0;
        double exponent = -1.0 / (tauSeconds * frameRate);

        // exp(-x) 在 x 很大时趋于 0，α 趋于 1（完全跟随）。
        // 在 x 很小时趋于 1，α 趋于 0（几乎不动）。数值上都不会溢出。
        return 1.0 - Math.Exp(exponent);
    }

    /// <summary>
    /// 对整条序列做包络平滑，返回新数组。
    ///
    /// <para>
    /// 逐样本遍历，<b>必须串行</b>。一万多帧的循环在这里只花几毫秒，
    /// 不值得为它做并行（也做不到，因为前后是递归依赖）。
    /// </para>
    ///
    /// <para>
    /// ⚠ 输入必须是<b>整流后</b>的非负值（频带电平已经满足）。
    /// 如果误传原始波形（有正负），包络会围绕 0 抖动，输出变成一条接近 0 的直线。
    /// 这里发现负值会抛异常而不是静默取绝对值 —— 因为静默处理会掩盖上游的 bug。
    /// </para>
    /// </summary>
    /// <param name="input">整流后的输入序列（非负）。</param>
    /// <param name="options">平滑参数。</param>
    /// <param name="frameRate">帧率（Hz）。⚠ 不是采样率。</param>
    /// <returns>与输入等长的新数组。</returns>
    /// <exception cref="ArgumentNullException">输入或参数为 null。</exception>
    /// <exception cref="ArgumentException">输入含负值，或参数非法。</exception>
    public static float[] Process(
        ReadOnlySpan<float> input,
        EnvelopeOptions options,
        double frameRate)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        if (input.IsEmpty)
        {
            return [];
        }

        double alphaAttack = AlphaFromTimeConstant(options.AttackTimeConstantMs, frameRate);
        double alphaRelease = options.Asymmetric
            ? AlphaFromTimeConstant(options.ReleaseTimeConstantMs, frameRate)
            : alphaAttack;

        var output = new float[input.Length];

        // 初始值：默认取第一帧，避免从 0 爬升造成的假「渐入」。
        double y = options.InitializeFromFirstSample ? input[0] : 0.0;

        for (int n = 0; n < input.Length; n++)
        {
            float x = input[n];

            if (x < 0f || float.IsNaN(x) || float.IsInfinity(x))
            {
                throw new ArgumentException(
                    $"输入第 {n} 个值为 {x}，包络平滑只接受有限的非负值。" +
                    "频带电平本身是非负的，出现负值说明上游传错了数据（比如传了原始波形）。",
                    nameof(input));
            }

            // 非对称：上升用 attack（快），下降用 release（慢）。
            // 判断用「新值是否大于当前值」而不是「导数正负」——前者对噪声更鲁棒。
            double alpha = x > y ? alphaAttack : alphaRelease;
            y += alpha * (x - y);

            // 理论上 y 一定落在 [0, max(input)] 内，但浮点误差可能让它略越界。
            // 存成 float 时顺手夹一下，避免下游看到 -1e-9 这种负数。
            output[n] = (float)Math.Max(0.0, y);
        }

        return output;
    }

    /// <summary>
    /// 对二维数据（帧 × 频带）逐带独立平滑。
    ///
    /// <para>
    /// 数据布局是扁平的「帧主序」：第 <c>f</c> 帧第 <c>b</c> 带位于
    /// <c>input[f * bandCount + b]</c>。这与 <see cref="SpectrumTrack"/> 的布局一致。
    /// </para>
    ///
    /// <para>
    /// ⚠ 每条带<b>独立</b>平滑，各自维护自己的 <c>y</c> 状态。
    /// 不能把不同带混在同一条递归里 —— 它们的量级差一个数量级，
    /// 混起来会让每带的包络被邻带的突变带偏。
    /// </para>
    ///
    /// <para>
    /// 实现上按「带」为外层循环而不是按「帧」：这样内存访问是跨帧跳跃的，
    /// 缓存局部性差一些，但每条带的 y 状态是局部变量，代码清晰不容易错。
    /// 帧数上万、带数只有 3，跳跃距离不大，实测影响可以忽略。
    /// </para>
    /// </summary>
    /// <param name="input">扁平化的帧主序数据，长度必须是 <paramref name="bandCount"/> 的整数倍。</param>
    /// <param name="bandCount">频带数。</param>
    /// <param name="options">平滑参数。</param>
    /// <param name="frameRate">帧率（Hz）。⚠ 不是采样率。</param>
    /// <returns>与输入等长的新数组。</returns>
    /// <exception cref="ArgumentException">数据长度不是频带数的整数倍。</exception>
    public static float[] ProcessBands(
        ReadOnlySpan<float> input,
        int bandCount,
        EnvelopeOptions options,
        double frameRate)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(bandCount, 1);

        if (input.Length % bandCount != 0)
        {
            throw new ArgumentException(
                $"数据长度 {input.Length} 不是频带数 {bandCount} 的整数倍，布局有误。",
                nameof(input));
        }

        if (input.IsEmpty)
        {
            return [];
        }

        int frameCount = input.Length / bandCount;
        var output = new float[input.Length];

        double alphaAttack = AlphaFromTimeConstant(options.AttackTimeConstantMs, frameRate);
        double alphaRelease = options.Asymmetric
            ? AlphaFromTimeConstant(options.ReleaseTimeConstantMs, frameRate)
            : alphaAttack;

        // 逐带处理：外层是带，内层是帧（沿时间轴串行）。
        for (int band = 0; band < bandCount; band++)
        {
            double y = options.InitializeFromFirstSample ? input[band] : 0.0;

            for (int frame = 0; frame < frameCount; frame++)
            {
                int index = frame * bandCount + band;
                float x = input[index];

                if (x < 0f || float.IsNaN(x) || float.IsInfinity(x))
                {
                    throw new ArgumentException(
                        $"第 {frame} 帧第 {band} 带的值为 {x}，包络平滑只接受有限的非负值。",
                        nameof(input));
                }

                double alpha = x > y ? alphaAttack : alphaRelease;
                y += alpha * (x - y);

                output[index] = (float)Math.Max(0.0, y);
            }
        }

        return output;
    }
}
