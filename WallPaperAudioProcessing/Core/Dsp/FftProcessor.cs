using System.Numerics;
using FftSharp;
using WallPaperAudioProcessing.Model.Analysis;
using WallPaperAudioProcessing.Model.Options;

namespace WallPaperAudioProcessing.Core.Dsp;

/// <summary>
/// 单帧的「加窗 → FFT → 单边幅度谱」流水线。
///
/// <para>
/// 设计成实例类而不是静态方法，是因为它持有一块复用的 FFT 缓冲区。
/// 一万多帧每帧 new 一个 <c>Complex[512]</c> 就是一万多次堆分配，
/// 生成的开销会盖过变换本身。做成实例后，一次分析只分配一次。
/// </para>
///
/// <para>
/// 线程约定：⚠ <b>非线程安全</b>。<see cref="ComputeMagnitudes"/> 会写内部缓冲区，
/// 所以一个实例只能被一个线程使用。当前分析流程是串行的，一个实例够用；
/// 如果以后改成 <c>Parallel.For</c> 并行处理帧，必须<b>每个线程各建一个实例</b>，
/// 不能共享。
/// </para>
///
/// <para>
/// 调用方：只由 <see cref="SpectrumAnalyzer"/> 创建和使用，生命周期与一次分析相同。
/// </para>
/// </summary>
internal sealed class FftProcessor
{
    /// <summary>FFT 的输入/输出缓冲区。原地变换，算完整个数组就是复数谱。</summary>
    private readonly Complex[] _buffer;

    /// <summary>预先算好的窗系数。不加窗时为空数组，走无分支的快路径。</summary>
    private readonly double[] _window;

    private readonly int _windowSize;

    /// <summary>
    /// 创建处理器并预先算好窗，后续每帧不再分配。
    /// </summary>
    /// <param name="fftSize">FFT 点数，必须是 2 的幂。大于窗长时多余部分补零。</param>
    /// <param name="windowSize">窗长（每帧实际填入的样本数）。</param>
    /// <param name="windowType">
    /// 窗函数类型。<see cref="WindowType.Rectangular"/> 等价于不加窗，会走无乘法的快路径。
    /// </param>
    internal FftProcessor(int fftSize, int windowSize, WindowType windowType)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fftSize, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(windowSize, 1);

        if (windowSize > fftSize)
        {
            throw new ArgumentException(
                $"窗长（{windowSize}）不能大于 FFT 点数（{fftSize}）。",
                nameof(windowSize));
        }

        if (!SpectrumAnalysisOptions.IsPowerOfTwo(fftSize))
        {
            throw new ArgumentException($"FFT 点数（{fftSize}）必须是 2 的幂。", nameof(fftSize));
        }

        FftSize = fftSize;
        BinCount = fftSize / 2 + 1;
        _windowSize = windowSize;
        _buffer = new Complex[fftSize];
        WindowType = windowType;

        // Create 对矩形窗返回空数组，正好用作「不加窗」的标志。
        _window = WindowFunctions.Create(windowType, windowSize);
    }

    /// <summary>FFT 点数。</summary>
    internal int FftSize { get; }

    /// <summary>单边谱的 bin 数，等于 <c>FftSize / 2 + 1</c>。</summary>
    internal int BinCount { get; }

    /// <summary>实际使用的窗函数类型。矩形窗表示不加窗。</summary>
    internal WindowType WindowType { get; }

    /// <summary>
    /// 计算一帧的单边幅度谱，结果写入 <paramref name="destination"/>。
    ///
    /// <para>
    /// 三步：
    /// 1. 样本乘窗后填入复数缓冲区，尾部补零；
    /// 2. 原地 FFT；
    /// 3. 取模长，中间各 bin 乘 2 把负频率那一半折过来。
    /// </para>
    ///
    /// <para>
    /// ⚠ 第 3 步的「乘 2」只对 <c>0 &lt; k &lt; N/2</c> 成立。DC（k=0）和奈奎斯特（k=N/2）
    /// 在双边谱里没有镜像伙伴，乘了就是错的。这是单边谱最常见的实现错误，
    /// 而且它只影响两端两个 bin，肉眼看频谱图时几乎发现不了。
    /// </para>
    /// </summary>
    /// <param name="frame">单声道样本切片，长度必须等于构造时的窗长。</param>
    /// <param name="destination">输出缓冲，长度必须等于 <see cref="BinCount"/>。</param>
    /// <exception cref="ArgumentException">长度不匹配。</exception>
    internal void ComputeMagnitudes(ReadOnlySpan<float> frame, Span<double> destination)
    {
        if (frame.Length != _windowSize)
        {
            throw new ArgumentException(
                $"帧长度 {frame.Length} 与窗长 {_windowSize} 不符。",
                nameof(frame));
        }

        if (destination.Length != BinCount)
        {
            throw new ArgumentException(
                $"输出缓冲长度 {destination.Length} 与 bin 数 {BinCount} 不符。",
                nameof(destination));
        }

        // 1. 填窗内的样本（乘窗），补零到 FFT 点数
        if (_window.Length > 0)
        {
            for (int n = 0; n < _windowSize; n++)
            {
                _buffer[n] = new Complex(frame[n] * _window[n], 0.0);
            }
        }
        else
        {
            for (int n = 0; n < _windowSize; n++)
            {
                _buffer[n] = new Complex(frame[n], 0.0);
            }
        }

        // 补零。上一帧的残留必须清掉，否则尾部会带着上一帧的数据参与变换。
        for (int n = _windowSize; n < FftSize; n++)
        {
            _buffer[n] = Complex.Zero;
        }

        // 2. 原地 FFT（FftSharp 的 Forward(Complex[]) 直接改写数组，无返回值）
        FFT.Forward(_buffer);

        // 3. 单边幅度谱
        int half = FftSize / 2;

        // DC 分量：实部即直流偏移，虚部理论上为 0。不乘 2。
        // 用 Math.Sqrt(re²+im²) 而不是 Complex.Magnitude：
        // 后者走的是 Math.Hypot（带溢出保护，代价是一次额外的判断），
        // 在百万次调用的热路径上这个差异是能测出来的。
        Complex dc = _buffer[0];
        destination[0] = Math.Sqrt(dc.Real * dc.Real + dc.Imaginary * dc.Imaginary);

        // 中间各 bin：能量 ×2（负频率那一半折过来）
        for (int k = 1; k < half; k++)
        {
            Complex c = _buffer[k];
            destination[k] = 2.0 * Math.Sqrt(c.Real * c.Real + c.Imaginary * c.Imaginary);
        }

        // 奈奎斯特 bin：不乘 2。FFT 点数为偶数时它一定存在。
        Complex nyquist = _buffer[half];
        destination[half] = Math.Sqrt(nyquist.Real * nyquist.Real + nyquist.Imaginary * nyquist.Imaginary);
    }
}
