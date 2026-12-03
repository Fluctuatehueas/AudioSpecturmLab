"""独立验证：用 numpy 复现 C# 侧的公式，逐条对照 Docs 里的结论。

不测 C# 代码本身（沙箱没有 .NET 运行时），只验证公式与边界是否和文档一致。
"""
import math
import numpy as np

ok = True


def check(name, cond, detail=""):
    global ok
    mark = "PASS" if cond else "FAIL"
    if not cond:
        ok = False
    print(f"[{mark}] {name} {detail}")


# ---------- 1. Hann 周期窗 ----------
def hann_periodic(n):
    k = np.arange(n)
    return 0.5 * (1.0 - np.cos(2.0 * np.pi * k / n))


def hann_symmetric(n):
    k = np.arange(n)
    return 0.5 * (1.0 - np.cos(2.0 * np.pi * k / (n - 1)))


for n in (256, 512, 1024):
    w = hann_periodic(n)
    cg = w.mean()
    en = n * (w ** 2).sum() / (w.sum() ** 2)
    check(f"Hann 周期窗 N={n} 相干增益≈0.5", abs(cg - 0.5) < 1e-12, f"= {cg:.12f}")
    check(f"Hann 周期窗 N={n} ENBW≈1.5", abs(en - 1.5) < 5e-3, f"= {en:.6f}")

# 周期版首尾不相等（这是它和对称版的关键区别）
ws = hann_periodic(512)
wss = hann_symmetric(512)
check("周期版 w[0]!=w[N-1]", ws[0] != ws[-1], f"w[0]={ws[0]:.6f} w[N-1]={ws[-1]:.6f}")
check("对称版 w[0]==w[N-1]", wss[0] == wss[-1], f"w[0]={wss[0]:.6f} w[N-1]={wss[-1]:.6f}")
check("两版均值差异极小", abs(ws.mean() - wss.mean()) < 1e-3,
      f"periodic={ws.mean():.9f} symmetric={wss.mean():.9f}")

# ---------- 2. 分帧计数 ----------
def count_frames(sample_count, window, hop):
    if sample_count < window:
        return 0
    return (sample_count - window) // hop + 1


check("分帧 1000/512/256 = 2", count_frames(1000, 512, 256) == 2)
check("分帧 512/512/256 = 1", count_frames(512, 512, 256) == 1)
check("分帧 511/512/256 = 0", count_frames(511, 512, 256) == 0)
check("分帧 768/512/256 = 2", count_frames(768, 512, 256) == 2)
check("分帧 769/512/256 = 2", count_frames(769, 512, 256) == 2)

# 用户实际素材：48k 双声道，2478048 交错样本
interleaved = 2478048
mono = interleaved // 2
frames_24k = count_frames(mono, 512, 256)
check("素材帧数（下混后 1239024 样本）", frames_24k == (mono - 512) // 256 + 1,
      f"= {frames_24k}")

# 最后一帧不能越界
last_start = (frames_24k - 1) * 256
check("最后一帧不越界", last_start + 512 <= mono,
      f"end={last_start + 512} <= {mono}")

# ---------- 3. 频带 bin 边界（ceil 版本） ----------
def build_bands(edges, fft_size, fs, bin_count):
    spacing = fs / fft_size
    out = []
    for i in range(len(edges) - 1):
        lo, hi = edges[i], edges[i + 1]
        start = math.ceil(lo * fft_size / fs)
        end = math.ceil(hi * fft_size / fs) - 1
        start = max(0, min(start, bin_count - 1))
        end = max(start, min(end, bin_count - 1))
        out.append((f"{lo:g}-{hi:g}", start, end, end - start + 1,
                    start * spacing, end * spacing))
    return out


edges = [20, 250, 2000, 8000]
bands_24k = build_bands(edges, 512, 24000, 257)
print("\n24 kHz / N=512 频带：")
for name, s, e, c, clo, chi in bands_24k:
    print(f"  {name:>12}  bin {s:3}-{e:3}  数量 {c:3}  覆盖 {clo:7.1f}-{chi:7.1f} Hz")

exp = [("20-250", 1, 5, 5), ("250-2000", 6, 42, 37), ("2000-8000", 43, 170, 128)]
for got, want in zip(bands_24k, exp):
    check(f"频带 {want[0]} bin 范围",
          (got[1], got[2], got[3]) == (want[1], want[2], want[3]),
          f"得到 {got[1]}-{got[2]} ({got[3]} 个)")

total = sum(b[3] for b in bands_24k)
check("自检：各带 bin 数之和 == 最后一带的 endBin", total == bands_24k[-1][2], f"{total} == {bands_24k[-1][2]}")

# 半开区间：每个带的覆盖上限必须严格小于名义上限
for name, s, e, c, clo, chi in bands_24k:
    hi = float(name.split("-")[1])
    check(f"频带 {name} 覆盖上限 < 名义上限", chi < hi, f"{chi:.2f} < {hi:g}")

# 相邻带不重叠、不遗漏
for i in range(len(bands_24k) - 1):
    check(f"频带 {i} 与 {i+1} 无重叠", bands_24k[i][2] < bands_24k[i + 1][1],
          f"{bands_24k[i][2]} < {bands_24k[i+1][1]}")

# 对照：floor(-1) 的错误版本会漏 bin
def build_bands_floor(edges, fft_size, fs, bin_count):
    out = []
    for i in range(len(edges) - 1):
        lo, hi = edges[i], edges[i + 1]
        start = math.ceil(lo * fft_size / fs)
        end = math.floor(hi * fft_size / fs) - 1
        start = max(0, min(start, bin_count - 1))
        end = max(start, min(end, bin_count - 1))
        out.append((start, end, end - start + 1))
    return out


wrong = build_bands_floor(edges, 512, 24000, 257)
print("\nfloor(-1) 错误版本对照：")
for i, (w, r) in enumerate(zip(wrong, bands_24k)):
    print(f"  带{i}: floor 版 {w[0]}-{w[1]} ({w[2]} 个) vs 正确 {r[1]}-{r[2]} ({r[3]} 个)")
check("floor 版确实会漏 bin", wrong[0][2] < bands_24k[0][3],
      f"{wrong[0][2]} < {bands_24k[0][3]}")

# ---------- 4. 单边谱：纯正弦峰值位置与 DC/Nyquist 不乘 2 ----------
fs, n = 24000, 512
t = np.arange(n) / fs
freq_test = 1000.0
signal = np.sin(2 * np.pi * freq_test * t)
windowed = signal * hann_periodic(n)
spec = np.fft.rfft(windowed, n=n)
mag = np.abs(spec)

# 我实现里的规则：DC 与 Nyquist 不乘 2，中间乘 2
mag_impl = mag.copy()
mag_impl[1:-1] *= 2.0

peak_bin = int(np.argmax(mag_impl))
expected_bin = freq_test * n / fs
check("纯 1kHz 正弦峰值落在正确 bin", abs(peak_bin - expected_bin) < 1.0,
      f"peak={peak_bin}, expected={expected_bin:.2f}")

spacing = fs / n
check("峰值频率误差 < 1 个 bin", abs(peak_bin * spacing - freq_test) <= spacing,
      f"{peak_bin * spacing:.2f} Hz vs {freq_test} Hz")

# 单边谱总能量（Parseval 近似）：
# 时域加窗后的能量 = sum(x_w^2)，频域 sum(|X|^2)/N 应近似相等（含镜像）
time_energy = np.sum(windowed ** 2)
freq_energy_two_sided = np.sum(np.abs(np.fft.fft(windowed)) ** 2) / n
check("Parseval 时域与双边频域能量一致",
      abs(time_energy - freq_energy_two_sided) / time_energy < 1e-9,
      f"{time_energy:.6f} vs {freq_energy_two_sided:.6f}")

# 单边谱 ×2 的正确性：正弦幅度 A 经加窗后，峰值 bin（×2）应约等于 A·N·CG。
# 必须用「正好落在 bin 中心」的频率，否则泄漏会把能量分到相邻 bin，
# 峰值只剩七成多 —— 那是泄漏，不是算法错。1 kHz 在 46.875 Hz 网格上落在
# 21.33，正是这种情况，所以上面的峰值位置检验用它，幅度检验换用整 bin 频率。
freq_exact = 21 * fs / n
sig_exact = np.sin(2 * np.pi * freq_exact * t) * hann_periodic(n)
mag_exact = np.abs(np.fft.rfft(sig_exact))
mag_exact[1:-1] *= 2.0
peak_exact = int(np.argmax(mag_exact))
expected_peak = 1.0 * n * 0.5
check("峰值 bin 落在整 bin 频率 21", peak_exact == 21, f"= {peak_exact}")
check("正弦峰值 bin（×2 后）≈ A·N·CG",
      abs(mag_exact[peak_exact] - expected_peak) / expected_peak < 1e-6,
      f"{mag_exact[peak_exact]:.4f} vs 期望 {expected_peak:.1f}")

# 对照：非整 bin 频率（1 kHz，偏 0.33 个 bin）峰值会下降，这是泄漏而非 bug。
# Hann 主瓣较宽，偏三分之一 bin 时峰值仍有九成多，比矩形窗温和得多。
leak_ratio = mag_impl[peak_bin] / expected_peak
check("非整 bin 频率峰值略降（泄漏，85%~99%）",
      0.85 < leak_ratio < 0.99,
      f"1 kHz 峰值是整 bin 幅度的 {leak_ratio * 100:.1f}%")

# 正确断言：双边谱能量 = 时域能量 × N
two_sided = np.abs(np.fft.fft(windowed)) ** 2
check("Parseval: Σ|X_two|² = N × Σx²",
      abs(two_sided.sum() / n - time_energy) / time_energy < 1e-9,
      f"{two_sided.sum() / n:.6f} vs {time_energy:.6f}")

# 正确断言：单边（未×2）与双边的关系是 S_two = 2·S_one − |X0|² − |X_{N/2}|²
one_sided_raw = mag ** 2
reconstructed = 2 * one_sided_raw.sum() - one_sided_raw[0] - one_sided_raw[-1]
check("单边/双边能量关系 S_two = 2·S_one − dc² − nyq²",
      abs(reconstructed - two_sided.sum()) / two_sided.sum() < 1e-9,
      f"{reconstructed:.4f} vs {two_sided.sum():.4f}")

# 反例：如果对全部 bin 统一乘 2（错误做法），就不会满足上面的关系
wrong_one_sided = (mag * 2) ** 2
check("对 DC/Nyquist 也乘 2 会破坏能量守恒",
      abs(wrong_one_sided.sum() - two_sided.sum()) / two_sided.sum() > 0.1,
      f"{wrong_one_sided.sum():.1f} vs {two_sided.sum():.1f}（差 "
      f"{(wrong_one_sided.sum() - two_sided.sum()) / two_sided.sum() * 100:.0f}%）")

# 若错误地对 DC/Nyquist 也乘 2，会引入偏差 —— 用一个带直流偏移的信号验证
sig_dc = signal + 0.5
spec_dc = np.abs(np.fft.rfft(sig_dc * hann_periodic(n)))
correct = spec_dc.copy()
correct[1:-1] *= 2
wrong_all = spec_dc * 2
check("DC 乘 2 会导致误差", not math.isclose(correct[0], wrong_all[0]),
      f"correct={correct[0]:.4f} wrong={wrong_all[0]:.4f}")

# ---------- 5. 频带 RMS 电平 ----------
def band_level(mag_spec, band, spacing):
    s, e = band[1], band[2]
    seg = mag_spec[s:e + 1]
    return math.sqrt(np.mean(seg ** 2))


levels = [band_level(mag_impl, b, spacing) for b in bands_24k]
print("\n1 kHz 正弦各带 RMS 电平：")
for (name, *_), lv in zip(bands_24k, levels):
    print(f"  {name:>12}: {lv:.6f}")

check("1kHz 正弦主要能量落在 Mid 带",
      levels[1] == max(levels),
      f"Mid={levels[1]:.4f} > Low={levels[0]:.4f}, High={levels[2]:.4f}")
check("静音信号电平为 0",
      band_level(np.zeros(257), bands_24k[1], spacing) == 0.0)

# ---------- 6. 空频带保护 ----------
# 窗长 256 @ 48k：Δf = 187.5 Hz，20-250 Hz 可能只剩 1 个 bin
tiny = build_bands(edges, 256, 48000, 129)
print("\n48 kHz / N=256 频带（演示低频 bin 不足）：")
for name, s, e, c, clo, chi in tiny:
    print(f"  {name:>12}  bin {s:3}-{e:3}  数量 {c:3}")
check("窗长过短时低频带 bin 数很少", tiny[0][3] <= 2, f"{tiny[0][3]} 个")

# ---------- 7. 帧率与 alpha ----------
for fsx, hop in ((24000, 256), (22050, 256), (48000, 512)):
    fr = fsx / hop
    print(f"\nFs={fsx}, hop={hop} → 帧率 {fr:.4f} Hz")
    for tau in (0.03, 0.09, 0.25, 0.5, 0.8):
        a = 1 - math.exp(-1 / (tau * fr))
        print(f"  tau={tau*1000:5.0f} ms → alpha={a:.5f}")

fr48 = 24000 / 256
alphas = {t: 1 - math.exp(-1 / (t * fr48)) for t in (0.03, 0.09, 0.25, 0.5, 0.8)}
doc = {0.03: 0.29922, 0.09: 0.11176, 0.25: 0.04177, 0.5: 0.02111, 0.8: 0.01324}
for t, want in doc.items():
    check(f"文档 alpha 表 tau={t*1000:.0f}ms", abs(alphas[t] - want) < 5e-6,
          f"算得 {alphas[t]:.5f} vs 文档 {want}")

print("\n" + ("=" * 50))
print("全部通过" if ok else "有失败项，见上方 FAIL")
print("=" * 50)
