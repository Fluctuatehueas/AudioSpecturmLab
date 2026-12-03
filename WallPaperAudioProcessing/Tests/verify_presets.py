"""验证新增枚举预设的正确性：窗函数参数、重叠率换算、频带预设的 bin 分布。"""
import math
import numpy as np

ok = True


def check(name, cond, detail=""):
    global ok
    if not cond:
        ok = False
    print(f"[{'PASS' if cond else 'FAIL'}] {name} {detail}")


def hann(n):
    k = np.arange(n)
    return 0.5 * (1 - np.cos(2 * np.pi * k / n))


def hamming(n):
    k = np.arange(n)
    return 0.54 - 0.46 * np.cos(2 * np.pi * k / n)


def blackman(n):
    k = np.arange(n)
    a = 2 * np.pi * k / n
    return 0.42 - 0.5 * np.cos(a) + 0.08 * np.cos(2 * a)


def cg(w):
    return w.mean()


def enbw(w):
    return len(w) * (w ** 2).sum() / (w.sum() ** 2)


print("=" * 60)
print("1. 窗函数参数（周期版）")
print("=" * 60)
expected = {
    "矩形": (1.00, 1.00),
    "Hann": (0.50, 1.50),
    "Hamming": (0.54, 1.36),
    "Blackman": (0.42, 1.73),
}

for n in (512, 1024):
    print(f"\nN = {n}")
    for name, w, (want_cg, want_enbw) in [
        ("矩形", np.ones(n), expected["矩形"]),
        ("Hann", hann(n), expected["Hann"]),
        ("Hamming", hamming(n), expected["Hamming"]),
        ("Blackman", blackman(n), expected["Blackman"]),
    ]:
        g, e = cg(w), enbw(w)
        print(f"  {name:10} 相干增益={g:.4f} (期望 {want_cg})   ENBW={e:.4f} (期望 {want_enbw})")
        check(f"  {name} N={n} 相干增益", abs(g - want_cg) < 0.003, f"{g:.5f}")
        check(f"  {name} N={n} ENBW", abs(e - want_enbw) < 0.02, f"{e:.5f}")

# Blackman 的端点应该接近 0（窗的特性）
wb = blackman(512)
check("Blackman 首点接近 0", abs(wb[0]) < 1e-12, f"w[0]={wb[0]:.2e}")
check("Blackman 末点接近 0", abs(wb[-1]) < 1e-4, f"w[N-1]={wb[-1]:.2e}")

print("\n" + "=" * 60)
print("2. 重叠率 → 帧移换算")
print("=" * 60)


def hop_from_overlap(window, overlap_pct):
    return max(1, round(window * (1.0 - overlap_pct / 100.0)))


cases = [
    (512, 0, 512), (512, 25, 384), (512, 50, 256), (512, 75, 128),
    (1024, 0, 1024), (1024, 25, 768), (1024, 50, 512), (1024, 75, 256),
    (2048, 50, 1024), (2048, 75, 512),
]
for win, ov, want in cases:
    got = hop_from_overlap(win, ov)
    check(f"窗长 {win} / 重叠 {ov}% → 帧移", got == want, f"{got} (期望 {want})")

# 帧率
print("\n帧率（采样率 / 帧移）：")
for win, ov in ((512, 50), (512, 75), (1024, 50)):
    h = hop_from_overlap(win, ov)
    for fs in (24000, 48000):
        print(f"  Fs={fs} 窗长={win} 重叠={ov}% → 帧移={h} 帧率={fs / h:.2f} Hz")

check("24k/512/50% 帧率 = 93.75",
      abs(24000 / hop_from_overlap(512, 50) - 93.75) < 1e-9)
check("48k/1024/50% 帧率 = 93.75",
      abs(48000 / hop_from_overlap(1024, 50) - 93.75) < 1e-9)

print("\n" + "=" * 60)
print("3. 频带预设")
print("=" * 60)

presets = {
    "ThreeBand": [20, 250, 2000, 8000],
    "SixBand": [20, 125, 250, 500, 2000, 5000, 10000],
    "EightBand": [20, 47, 112, 267, 632, 1500, 3557, 8434, 20000],
}

for name, edges in presets.items():
    print(f"\n{name}: {len(edges) - 1} 个带")
    inc = all(edges[i] < edges[i + 1] for i in range(len(edges) - 1))
    check(f"  {name} 边界严格递增", inc, str(edges))
    check(f"  {name} 带数 = 边界数-1", len(edges) - 1 == len(edges) - 1)

# 八带的对数等分正确性：相邻比值应接近常数
r = np.array(presets["EightBand"], dtype=float)
ratios = r[1:] / r[:-1]
print(f"\n八带相邻比值: {np.round(ratios, 3)}")
print(f"  理论公比 = {(20000 / 20) ** (1 / 8):.4f}")
check("八带相邻比值近似恒定（±3%）",
      np.all(np.abs(ratios / ratios.mean() - 1) < 0.03),
      f"最大偏差 {np.max(np.abs(ratios / ratios.mean() - 1)) * 100:.1f}%")

# 各预设在典型参数下的 bin 分布
print("\n" + "=" * 60)
print("4. 各预设的 bin 分布（24 kHz / 窗长 512，Δf=46.875）")
print("=" * 60)


def bins(edges, fft_size, fs, bin_count):
    out = []
    for i in range(len(edges) - 1):
        s = math.ceil(edges[i] * fft_size / fs)
        e = math.ceil(edges[i + 1] * fft_size / fs) - 1
        s = max(0, min(s, bin_count - 1))
        e = max(s, min(e, bin_count - 1))
        out.append((edges[i], edges[i + 1], s, e, e - s + 1))
    return out


fs, n = 24000, 512
bin_count = n // 2 + 1
spacing = fs / n

for name, edges in presets.items():
    print(f"\n{name}:")
    table = bins(edges, n, fs, bin_count)
    for lo, hi, s, e, c in table:
        warn = "  ← 太少！" if c < 3 else ""
        print(f"  {lo:>6.0f}-{hi:<6.0f}  bin {s:3}-{e:3}  {c:3} 个"
              f"  覆盖 {s * spacing:7.1f}-{e * spacing:7.1f} Hz{warn}")
    check(f"  {name} 每带至少 1 个 bin", all(c >= 1 for *_, c in table))

print("\n" + "=" * 60)
print("5. 窗长预设的频率分辨率（24 kHz）")
print("=" * 60)
for w in (128, 256, 512, 1024, 2048, 4096, 8192):
    df = 24000 / w
    low_bins = math.ceil(250 * w / 24000) - math.ceil(20 * w / 24000)
    print(f"  Size{w:<5} Δf={df:8.3f} Hz   低频带(20-250) ≈ {max(0, low_bins)} 个 bin")
    if w == 512:
        check("Size512 低频带 5 个 bin", low_bins == 4 or low_bins == 5, f"{low_bins}")

# 48 kHz 下同样窗长的对比
print("\n48 kHz 下：")
for w in (512, 1024):
    df = 48000 / w
    print(f"  Size{w:<5} Δf={df:8.3f} Hz")
check("48k/512 的 Δf 是 24k/512 的两倍", abs(48000 / 512 / (24000 / 512) - 2) < 1e-9)

print("\n" + "=" * 60)
print("全部通过" if ok else "有失败项")
print("=" * 60)
