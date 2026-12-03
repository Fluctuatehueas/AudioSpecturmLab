"""验证 16 带预设与时间插值：边界、bin 分布、插值行为、边界夹取。"""
import math
import numpy as np

ok = True


def check(name, cond, detail=""):
    global ok
    if not cond:
        ok = False
    print(f"[{'PASS' if cond else 'FAIL'}] {name} {detail}")


# ============ 1. MakeLogarithmicEdges ============
print("=" * 64)
print("1. 几何分带生成：MakeLogarithmicEdges")
print("=" * 64)


def make_log_edges(low, high, n):
    ratio = (high / low) ** (1.0 / n)
    edges = []
    cur = low
    for _ in range(n + 1):
        edges.append(cur)
        cur *= ratio
    edges[n] = high  # 钉住最后一项
    return edges


# 与 C# 静态字段一致的 16 带
e16 = make_log_edges(60.0, 8000.0, 16)
print(f"16 带 (60-8000 Hz) 边界：")
print(f"  {', '.join(f'{x:.2f}' for x in e16)}")

check("边界数量 = 17", len(e16) == 17)
check("严格递增", all(e16[i] < e16[i + 1] for i in range(16)))
check("首项精确等于 60", abs(e16[0] - 60.0) < 1e-12, f"{e16[0]}")
check("末项精确等于 8000", abs(e16[-1] - 8000.0) < 1e-9, f"{e16[-1]}")

r = np.array(e16)
ratios = r[1:] / r[:-1]
print(f"  相邻比值: {np.round(ratios, 5)}")
print(f"  理论公比: {(8000 / 60) ** (1 / 16):.6f}")
check("相邻比值恒定（±1e-9）",
      np.allclose(ratios, ratios[0], rtol=1e-9),
      f"最大偏差 {np.max(np.abs(ratios / ratios[0] - 1)):.2e}")

# 其他带数的通用性
for n in (3, 8, 16, 32):
    e = make_log_edges(20, 20000, n)
    check(f"  n={n:2} 生成正确",
          len(e) == n + 1 and all(e[i] < e[i + 1] for i in range(n)))

# ============ 2. 16 带在 24k/窗长 2048 下的 bin 分布 ============
print("\n" + "=" * 64)
print("2. 16 带 bin 分布（24 kHz / 窗长 2048，Δf=11.719 Hz）")
print("=" * 64)

fs, n = 24000, 2048
bin_count = n // 2 + 1  # 单边谱
spacing = fs / n


def band_bins(edges, n, fs, bin_count):
    out = []
    for i in range(len(edges) - 1):
        s = math.ceil(edges[i] * n / fs)
        e = math.ceil(edges[i + 1] * n / fs) - 1
        s = max(0, min(s, bin_count - 1))
        e = max(s, min(e, bin_count - 1))
        out.append((s, e, e - s + 1))
    return out


bb = band_bins(e16, n, fs, bin_count)
print(f"  bin 数: {[c for _, _, c in bb]}")
print(f"  单 bin 带: {sum(1 for _, _, c in bb if c == 1)}/16")
print(f"  不足 3 bin 的带: {sum(1 for _, _, c in bb if c < 3)}/16")

counts = [c for _, _, c in bb]
check("每带至少 1 个 bin", all(c >= 1 for c in counts))
check("bin 数单调递增（几何分带必然）",
      all(counts[i] <= counts[i + 1] for i in range(len(counts) - 1)),
      f"{counts}")
check("不超过 2 根柱子 bin 数 < 3", sum(1 for c in counts if c < 3) <= 2,
      f"{sum(1 for c in counts if c < 3)} 根")

# 自检：各带 bin 数之和 == 末带 endBin - 首带 startBin + 1
total = sum(counts)
expected = bb[-1][1] - bb[0][0] + 1
check("bin 总数自检（含正确起点偏移）", total == expected,
      f"{total} == {bb[-1][1]} - {bb[0][0]} + 1 = {expected}")

print(f"  首带 bin 起点: {bb[0][0]}（60 Hz / 11.719 = {60 / spacing:.3f} → ceil）")
print(f"  末带 bin 终点: {bb[-1][1]}")
print(f"  实际覆盖: 首带 {bb[0][0] * spacing:.1f}-{bb[0][1] * spacing:.1f} Hz, "
      f"末带 {bb[-1][0] * spacing:.1f}-{bb[-1][1] * spacing:.1f} Hz")

# 相邻带连续性
gaps = [(bb[i][1], bb[i + 1][0]) for i in range(len(bb) - 1)]
check("相邻带首尾相接（无空隙无重叠）",
      all(g[0] + 1 == g[1] for g in gaps),
      f"{sum(1 for g in gaps if g[0] + 1 != g[1])} 处断点")

# ============ 3. 对比：不同起点与窗长的稳定性 ============
print("\n" + "=" * 64)
print("3. 参数对比：柱数 × 窗长 × 起点")
print("=" * 64)

print(f"\n  {'窗长':>6} {'起点':>6} {'柱数':>5} {'1bin柱':>7} {'<3bin柱':>8}  评价")
configs = []
for win in (512, 1024, 2048):
    for low in (20, 60):
        for nb in (16, 32):
            e = make_log_edges(low, 8000, nb)
            bc = band_bins(e, win, 24000, win // 2 + 1)
            c = [x[2] for x in bc]
            one = sum(1 for x in c if x == 1)
            few = sum(1 for x in c if x < 3)
            if few == 0:
                verdict = "✓ 全稳"
            elif few <= nb // 8:
                verdict = "○ 可接受"
            else:
                verdict = "× 抖"
            configs.append((win, low, nb, one, few, verdict))
            print(f"  {win:>6} {low:>6} {nb:>5} {one:>7} {few:>8}  {verdict}")

best = [c for c in configs if c[5] == "✓ 全稳"]
print(f"\n  「全稳」配置数量: {len(best)}")
# 实测结论：2048 窗长下最多做到只有 1 根不稳，做不到 0 根。
# 要做到全部 ≥3 bin 必须上窗长 4096（下面单独验证）。
check("2048 窗长下做不到 0 根不稳（这是 FFT 分辨率的硬限制）",
      len(best) == 0, f"意外找到 {len(best)} 个全稳配置")

# 推荐配置：窗口 2048 + 起点 60 + 16 柱
rec = [c for c in configs if c[0] == 2048 and c[1] == 60 and c[2] == 16][0]
print(f"  推荐配置 (2048, 60Hz, 16柱): 1bin柱 {rec[3]}, <3bin柱 {rec[4]}, {rec[5]}")
check("推荐配置只有 1 根不稳", rec[4] == 1, f"{rec[4]} 根")

# 窗长 4096 才能全稳，代价是帧率减半
e16_check = make_log_edges(60, 8000, 16)
c4096 = [x[2] for x in band_bins(e16_check, 4096, 24000, 4096 // 2 + 1)]
print(f"\n  窗长 4096: bin 数 {c4096[:6]}... 不足 3 bin 的带 {sum(1 for x in c4096 if x < 3)}/16")
check("窗长 4096 可做到全部 ≥3 bin",
      sum(1 for x in c4096 if x < 3) == 0,
      f"{sum(1 for x in c4096 if x < 3)} 根")
print(f"    代价：帧率降到 {24000 / 2048:.2f} Hz（窗长 2048 时是 {24000 / 1024:.2f} Hz）")

# ============ 4. 时间插值 ============
print("\n" + "=" * 64)
print("4. 时间插值：GetInterpolatedFrame")
print("=" * 64)


def interpolate(frames, frame_rate, seconds, band_count):
    """模拟 C# 的 GetInterpolatedFrame。"""
    frame_count = len(frames)
    if frame_count == 0:
        return [0.0] * band_count
    position = seconds * frame_rate
    if math.isnan(position) or position <= 0:
        return list(frames[0])
    if position >= frame_count - 1:
        return list(frames[-1])
    lower = int(math.floor(position))
    w = position - lower
    a, b = frames[lower], frames[lower + 1]
    return [a[i] + (b[i] - a[i]) * w for i in range(band_count)]


# 3 带，帧值已知
frames = [
    [0.0, 0.0, 0.0],
    [1.0, 2.0, 3.0],
    [0.5, 0.5, 0.5],
]
fr = 10.0  # 10 Hz，每帧 0.1s

check("t=0 取第 0 帧", interpolate(frames, fr, 0.0, 3) == [0.0, 0.0, 0.0])
check("t=0.1 取第 1 帧", interpolate(frames, fr, 0.1, 3) == [1.0, 2.0, 3.0])

mid = interpolate(frames, fr, 0.05, 3)
print(f"  t=0.05（帧 0 与 1 的中点）→ {mid}")
# 帧 0 = [0,0,0]，帧 1 = [1,2,3]，中点应为各自的一半，不是全 0.5
check("中点插值 = 两帧逐元素平均",
      all(abs(mid[i] - (frames[1][i] / 2)) < 1e-9 for i in range(3)),
      f"{mid} vs 期望 {[x / 2 for x in frames[1]]}")

mid2 = interpolate(frames, fr, 0.15, 3)
print(f"  t=0.15（帧 1 与 2 的中点）→ {mid2}")
check("第二段中点插值正确",
      abs(mid2[0] - 0.75) < 1e-9 and abs(mid2[1] - 1.25) < 1e-9,
      f"{mid2}")

# 夹取
check("负时间夹到第 0 帧", interpolate(frames, fr, -5.0, 3) == [0.0, 0.0, 0.0])
check("超时长夹到最后一帧", interpolate(frames, fr, 999.0, 3) == [0.5, 0.5, 0.5])
check("NaN 时间夹到第 0 帧", interpolate(frames, fr, float("nan"), 3) == [0.0, 0.0, 0.0])

# 插值结果必须落在相邻两帧之间（不越界）
rng = np.random.default_rng(3)
test_frames = rng.random((50, 8)).tolist()
violations = 0
for t in np.linspace(0, 4.9, 200):
    v = interpolate(test_frames, 10.0, float(t), 8)
    pos = t * 10.0
    lo = int(max(0, min(math.floor(pos), 48)))
    hi = min(lo + 1, 49)
    for i in range(8):
        lower = min(test_frames[lo][i], test_frames[hi][i])
        upper = max(test_frames[lo][i], test_frames[hi][i])
        if not (lower - 1e-9 <= v[i] <= upper + 1e-9):
            violations += 1
check("插值结果始终落在相邻帧之间", violations == 0, f"{violations} 处越界")

# 单帧情况
check("单帧序列任何时刻都返回该帧",
      interpolate([[0.7, 0.8]], 10.0, 5.0, 2) == [0.7, 0.8])

# ============ 5. 用户素材的实际帧数 ============
print("\n" + "=" * 64)
print("5. 用户素材（48k 立体声，2478048 交错样本，51.626s）")
print("=" * 64)

mono_samples = 2478048 // 2
for label, fs_used, win, hop in (
    ("缩略（不降采样 48k）", 48000, 2048, 1024),
    ("假设降到 24k", 24000, 1024, 512),
):
    frames_n = (mono_samples - win) // hop + 1 if mono_samples >= win else 0
    frame_rate = fs_used / hop
    print(f"  {label}: 窗长 {win}, 帧移 {hop} → {frames_n} 帧, 帧率 {frame_rate:.3f} Hz")
    check(f"  {label} 帧数 > 0", frames_n > 0, f"{frames_n}")

# 48k 不降采样 + 窗长 2048
frames_48k = (mono_samples - 2048) // 1024 + 1
fr_48k = 48000 / 1024
print(f"\n  48k + 窗长 2048: {frames_48k} 帧 @ {fr_48k:.3f} Hz")
check("48k 窗长2048 帧率 = 46.875", abs(fr_48k - 46.875) < 1e-9, f"{fr_48k}")

# 16 带在 48k / 窗长 2048 下的 bin 分布
e16_48 = make_log_edges(60, 8000, 16)
bb48 = band_bins(e16_48, 2048, 48000, 2048 // 2 + 1)
c48 = [x[2] for x in bb48]
print(f"  16 带 bin 数 (48k/2048): {c48}")
print(f"  不足 3 bin 的带: {sum(1 for x in c48 if x < 3)}/16")
# 48k 下 Δf 翻倍，所以窗长 2048 不够 —— 等价于 24k 下的窗长 1024
check("48k + 窗长 2048 不够（等价于 24k/1024）",
      sum(1 for x in c48 if x < 3) == 4,
      f"{sum(1 for x in c48 if x < 3)} 根（与 24k/1024 一致）")

# 48k 要用 4096 才能达到 24k/2048 的效果
bb48_4096 = band_bins(e16_48, 4096, 48000, 4096 // 2 + 1)
c48_4096 = [x[2] for x in bb48_4096]
print(f"  16 带 bin 数 (48k/4096): {c48_4096}")
check("48k + 窗长 4096 等价于 24k/2048",
      c48_4096 == [x[2] for x in band_bins(e16_check, 2048, 24000, 2048 // 2 + 1)],
      f"{c48_4096[:4]} vs 24k/2048 的 {[x[2] for x in band_bins(e16_check, 2048, 24000, 2048 // 2 + 1)][:4]}")
print(f"    但 48k/4096 每帧 FFT 规模是 24k/2048 的 2 倍，且样本数多一倍 → 总算力约 4 倍")

print("\n" + "=" * 64)
print("全部通过" if ok else "有失败项，见上方 FAIL")
print("=" * 64)
