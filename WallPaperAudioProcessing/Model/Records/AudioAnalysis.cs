using WallPaperAudioProcessing.Model.Analysis;

namespace WallPaperAudioProcessing.Model.Records;

/// <summary>
/// 一次完整分析的产物：样本数据 + 静态描述。
///
/// <para>
/// 之所以把两者打包，是因为它们来自同一次文件读取。
/// 如果让调用方分别请求「读样本」和「读信息」，同一个文件就要解码两遍，
/// 一首三分钟的歌会白烧几百毫秒。
/// </para>
///
/// <para>
/// 线程约定：记录本身不可变，两个成员也都是只读的，
/// 因此整个对象可安全跨线程共享。<see cref="AudioClip"/> 内部的数组不再变动。
/// </para>
/// </summary>
/// <param name="Clip">解码后的样本容器，DSP 阶段真正要处理的东西。</param>
/// <param name="Info">对应的静态描述快照，用于展示与诊断。</param>
public sealed record AudioAnalysis(AudioClip Clip, AudioFileInfo Info);
