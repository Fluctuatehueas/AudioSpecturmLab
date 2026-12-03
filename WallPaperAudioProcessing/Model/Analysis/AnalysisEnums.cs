using WallPaperAudioProcessing.Model.Options;
using WallPaperAudioProcessing.Utils;

namespace WallPaperAudioProcessing.Model.Analysis;

/// <summary>
/// 窗函数类型。决定加窗时乘什么曲线。
///
/// <para>
/// 选窗的本质是「主瓣宽度」与「旁瓣高度」之间的取舍：
/// 主瓣越窄频率分辨力越好，旁瓣越低泄漏越少。两者无法兼得。
/// </para>
///
/// <para>
/// 🎯 没有特殊理由就用 <see cref="Hann"/>。
/// </para>
/// </summary>
public enum WindowType
{
    /// <summary>
    /// 矩形窗（等于不加窗）。主瓣最窄，但旁瓣高达 −13 dB，强信号会把邻近的弱成分
    /// 完全淹没。只在「信号本来就是整数周期」或「只想看原始截断效果」时用。
    ///
    /// <para>
    /// 这里等价于「关闭加窗」，实现上会走无乘法的快路径。
    /// </para>
    /// </summary>
    Rectangular = 0,

    /// <summary>
    /// Hann 窗（周期版）。旁瓣 −31 dB，主瓣宽度是矩形窗的 2 倍。
    ///
    /// <para>
    /// 通用首选：泄漏压得够低，主瓣又没宽到把邻近频率糊掉。相干增益 0.5。
    /// </para>
    ///
    /// <para>
    /// ⚠ 用的是<b>周期版</b>（分母 N）而不是对称版（分母 N−1）。后者是给滤波器设计用的，
    /// 用在 STFT 上会让频谱轻微不对称 —— 数值只差一点点，但和别人对拍时永远对不上。
    /// </para>
    /// </summary>
    Hann = 1,

    /// <summary>
    /// Hamming 窗（周期版）。旁瓣 −43 dB，但远端滚降不如 Hann 快。
    ///
    /// <para>
    /// 适合「邻近的强信号泄漏很烦，但远处的不太在意」的情况。相干增益 0.54。
    /// </para>
    /// </summary>
    Hamming = 2,

    /// <summary>
    /// Blackman 窗（周期版）。旁瓣 −58 dB，主瓣宽度是矩形窗的 3 倍。
    ///
    /// <para>
    /// 适合「强信号旁边有个很弱的成分要观察」的场合，代价是频率分辨率更差。
    /// 做音乐能量映射时没必要用，Hann 就够。
    /// </para>
    /// </summary>
    Blackman = 3,
}

/// <summary>
/// 帧移相对窗长的重叠比例。
///
/// <para>
/// 直接填帧移（<see cref="SpectrumAnalysisOptions.HopSize"/>）要自己算
/// <c>窗长 × (1 − 重叠率)</c>，容易算错；用这个枚举则一眼看得出重叠了多少。
/// </para>
///
/// <para>
/// 帧率 = <c>采样率 / 帧移</c>，所以重叠越多帧率越高、算力越大。
/// </para>
/// </summary>
public enum OverlapRatio
{
    /// <summary>不重叠（帧移 = 窗长）。帧率最低，瞬态可能整帧丢失。不推荐。</summary>
    None = 0,

    /// <summary>25% 重叠（帧移 = 窗长 × 0.75）。算力最省，但时间上的连续性一般。</summary>
    Quarter = 25,

    /// <summary>
    /// 50% 重叠（帧移 = 窗长 / 2）。🎯 推荐值，标准做法。
    ///
    /// <para>
    /// 在 24 kHz、窗长 512 下得到帧率 93.75 Hz，覆盖 60 / 120 Hz 渲染都没问题。
    /// </para>
    /// </summary>
    Half = 50,

    /// <summary>75% 重叠（帧移 = 窗长 / 4）。更连续，但算力和内存翻倍。</summary>
    ThreeQuarters = 75,
}

/// <summary>
/// 窗长预设。都是 2 的幂，直接强转成 <see cref="int"/> 即可当样本数用。
///
/// <para>
/// 为什么不直接用 int：<c>WindowSize</c> 是 int 属性，用户很容易填一个 500 或 1000
/// 这样的「整数」，结果 FFT 因为不是 2 的幂而报错。用这个枚举能把这个坑挡在外面。
/// </para>
///
/// <para>
/// 频率分辨率 Δf = 采样率 / 窗长。24 kHz 下的实际值：
/// </para>
/// <list type="table">
/// <item><term>128</term><description>187.5 Hz —— 低频完全测不到</description></item>
/// <item><term>256</term><description>93.75 Hz —— 低频带只剩 2 个 bin</description></item>
/// <item><term>512</term><description>46.875 Hz —— 🎯 推荐，低频带 5 个 bin</description></item>
/// <item><term>1024</term><description>23.4 Hz —— 低频更好，但帧率减半</description></item>
/// <item><term>2048</term><description>11.7 Hz —— 想分析音高时才用</description></item>
/// <item><term>4096</term><description>5.9 Hz —— 瞬态已经很糊</description></item>
/// <item><term>8192</term><description>2.9 Hz —— 基本跟不上鼓点</description></item>
/// </list>
/// </summary>
public enum FftWindowSize
{
    /// <summary>128 样本。太小，低频带几乎一个 bin 都没有。仅用于快速验证。</summary>
    Size128 = 128,

    /// <summary>256 样本。低频勉强，瞬态灵敏。适合「只要鼓点、不要低音」的场合。</summary>
    Size256 = 256,

    /// <summary>
    /// 512 样本。🎯 24 kHz 采样下的推荐值，Δf = 46.875 Hz。
    ///
    /// <para>
    /// 这个窗长下 20–250 Hz 能分到 5 个 bin，是「低频能用」的下限。
    /// 如果你用 48 kHz 原始采样率分析，这个位置对应的是 1024。
    /// </para>
    /// </summary>
    Size512 = 512,

    /// <summary>1024 样本。低频更准，但帧率减半（24 kHz 下 46.9 Hz）。</summary>
    Size1024 = 1024,

    /// <summary>2048 样本。想分辨音高的时候才需要，律动映射用不到。</summary>
    Size2048 = 2048,

    /// <summary>4096 样本。瞬态已经糊成一片，只适合稳态分析。</summary>
    Size4096 = 4096,

    /// <summary>8192 样本。频率精度很高，但完全跟不上鼓点。仅在离线精细分析时用。</summary>
    Size8192 = 8192,
}

/// <summary>
/// 频带划分预设。省掉手写边界数组的麻烦，也避免写出不递增的边界。
///
/// <para>
/// 具体边界值见 <see cref="BandPresets"/>。所有预设都是左闭右开区间。
/// </para>
/// </summary>
public enum BandPreset
{
    /// <summary>
    /// 三带：20–250 / 250–2000 / 2000–8000 Hz。
    ///
    /// <para>
    /// 🎯 推荐值。相机只有缩放、位移、旋转三个自由度，一个轴对一个带，不多不少。
    /// </para>
    ///
    /// <para>
    /// 分工：低频给缩放（鼓、贝斯）、中频给位移（人声、旋律）、高频给旋转辅助判断。
    /// </para>
    /// </summary>
    ThreeBand = 0,

    /// <summary>
    /// 六带：20–125 / 125–250 / 250–500 / 500–2000 / 2000–5000 / 5000–10000 Hz。
    ///
    /// <para>
    /// 按「音乐成分」切，不是等宽。适合做频谱柱状图，或想让低频再多一点区分度时。
    /// </para>
    ///
    /// <para>
    /// ⚠ 第一带（20–125 Hz）在 24 kHz / 窗长 512 下只有 <b>2 个 bin</b>，
    /// 数值不稳定，直接驱动视觉会抖，必须先重度平滑。
    /// 想让六带都能用，需要把窗长加到 1024（代价是帧率减半）。
    /// </para>
    /// </summary>
    SixBand = 1,

    /// <summary>
    /// 八带：20–20000 Hz 按对数等分（每带约 2.37 倍）。
    ///
    /// <para>
    /// 几何级数划分，每带的中心频率都落在音乐上等距的位置。
    /// 适合做完整的频谱可视化，不适合直接驱动三轴律动 —— 带太多，单个带的能量太不稳定。
    /// </para>
    ///
    /// <para>
    /// ⚠ <b>两个实测出来的坑</b>（24 kHz 采样、窗长 512 下）：
    /// </para>
    /// <list type="number">
    /// <item>
    /// 前两带（20–47、47–112 Hz）各只有 <b>1 个 bin</b>，数值会剧烈跳动。
    /// 想用这两带必须先重度平滑，或者加长窗长。
    /// </item>
    /// <item>
    /// 最后一带名义上到 20000 Hz，但 24 kHz 采样的奈奎斯特频率只有 12000 Hz，
    /// 实际覆盖会被夹到 <b>8434–12000 Hz</b>。这不是 bug，而是采样定理的硬限制 ——
    /// 想看 20 kHz 就必须用 40 kHz 以上的采样率。
    /// </item>
    /// </list>
    /// </summary>
    EightBand = 2,

    /// <summary>
    /// 十六带：60–8000 Hz 几何等分，公比约 1.358。
    ///
    /// <para>
    /// 🎯 <b>画频谱柱状图用这个。</b>16 根柱子是「看起来像频谱」和「数值稳定」的
    /// 平衡点 —— 32 根的话低频至少有 8 根柱子只覆盖 1 个 bin，会剧烈跳动。
    /// </para>
    ///
    /// <para>
    /// 起点定在 60 Hz 而不是 20 Hz 是刻意的：几何分带下第一带最窄，
    /// 20 Hz 起点会让它只覆盖 20–24 Hz（不到一个 bin 宽，24 kHz / 窗长 2048 时
    /// Δf = 11.7 Hz）。抬到 60 Hz 后第一带覆盖 60–81 Hz，虽然仍只有 1 个 bin，
    /// 但至少是完整的 bin 区间。代价是放弃 60 Hz 以下 —— 那一段主要是轰鸣，
    /// 对柱状图观感影响不大。
    /// </para>
    ///
    /// <para>
    /// ⚠ 配这套带要用长窗（2048），否则低频柱子的 bin 数不够。
    /// 窗长 2048 在 24 kHz 下帧率只有 23.4 Hz —— 对柱状图够用，对相机律动太低，
    /// 所以可视化参数和律动参数应该是两套。
    /// </para>
    /// </summary>
    SixteenBand = 3,
}
