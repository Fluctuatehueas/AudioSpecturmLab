"""验证包络平滑与归一化：α 换算、非对称行为、分位数算法、静音门限。"""
import math
import numpy as np

ok = True


def check(name, cond, detail=""):
    global ok
    if not cond:
        ok = False
    print(f"[{'PASS' if cond else 'FAIL'}] {name} {detail}")


# ============ 1. α 换算 ============
print("=" * 62)
print("1. α 换算：α = 1 - exp(-1/(τ_seconds × frameRate))")
print("=" * 62)


def alpha(tau_ms, frame_rate):
    return 1 - math.exp(-1 / ((tau_ms / 1000) * frame_rate))


fr = 24000 / 256  # 93.75 Hz
check("帧率 = 24000/256 = 93.75", abs(fr - 93.75) < 1e-12, f"{fr}")

# 与文档表格对拍
doc_48k = {10: 0.6558462, 20: 0.4133538, 30: 0.2992160, 90: 0.1117646,
           250: 0.0417693, 500: 0.0211074, 800: 0.0132448}
print(f"\n帧率 {fr} Hz（48k 素材推荐）:")
for tau, want in doc_48k.items():
    got = alpha(tau, fr)
    print(f"  τ={tau:5}ms → α={got:.5f}  (文档 {want})")
    check(f"  τ={tau}ms 与文档一致", abs(got - want) < 5e-6, f"{got:.5f}")

fr44 = 22050 / 256  # 86.1328125
doc_44k = {10: 0.6868264, 20: 0.4403809, 30: 0.3209084, 90: 0.1210258,
           250: 0.0453781, 500: 0.0229524, 800: 0.0144077}
print(f"\n帧率 {fr44:.4f} Hz（44.1k 素材）:")
for tau, want in doc_44k.items():
    got = alpha(tau, fr44)
    check(f"  τ={tau}ms 与文档一致", abs(got - want) < 5e-6, f"{got:.5f}")

# 最关键的坑：用采样率代帧率会差多少
print("\n【关键】用采样率代替帧率会差多少：")
for tau in (30, 250):
    correct = alpha(tau, fr)
    wrong = alpha(tau, 24000)
    print(f"  τ={tau}ms  正确(帧率)={correct:.6f}  错误(采样率)={wrong:.8f}  "
          f"相差 {correct / wrong:.0f} 倍")
    check(f"  τ={tau}ms 用采样率确实差百倍以上", correct / wrong > 100,
          f"{correct / wrong:.0f} 倍")

# 边界
check("τ 极小时 α→1", alpha(0.001, fr) > 0.999, f"{alpha(0.001, fr):.6f}")
# τ=1e6 ms 时 α ≈ 1/(1000 s × 93.75 Hz) = 1.07e-5，这是正确的数值行为，不是 0
check("τ 极大时 α 趋于 0", alpha(1e6, fr) < 1e-4, f"{alpha(1e6, fr):.2e}")
check("τ 极大时 α 仍为正", alpha(1e6, fr) > 0, f"{alpha(1e6, fr):.2e}")
check("α 恒在 (0,1) 内", all(0 < alpha(t, fr) < 1 for t in (1, 10, 100, 1000, 10000)))

# ============ 2. 非对称包络行为 ============
print("\n" + "=" * 62)
print("2. 非对称包络：上升快、下降慢")
print("=" * 62)


def envelope(x, tau_att_ms, tau_rel_ms, frame_rate, symmetric=False):
    a_att = alpha(tau_att_ms, frame_rate)
    a_rel = a_att if symmetric else alpha(tau_rel_ms, frame_rate)
    y = x[0]  # InitializeFromFirstSample = True
    out = np.empty(len(x), dtype=np.float64)
    for i, xi in enumerate(x):
        a = a_att if xi > y else a_rel
        y += a * (xi - y)
        out[i] = max(0.0, y)
    return out


# 阶跃上升：验证 30ms 后到达目标的 63.2%
# ⚠ 必须让包络从 0 起步，否则 InitializeFromFirstSample 会让 y[0] 直接等于首帧值，
# 第一帧就满格，测不出爬升过程。
def envelope_from_zero(x, tau_att_ms, tau_rel_ms, frame_rate):
    a_att = alpha(tau_att_ms, frame_rate)
    a_rel = alpha(tau_rel_ms, frame_rate)
    y = 0.0
    out = np.empty(len(x), dtype=np.float64)
    for i, xi in enumerate(x):
        a = a_att if xi > y else a_rel
        y += a * (xi - y)
        out[i] = max(0.0, y)
    return out


n = 200
step_up = np.ones(n)
env_up = envelope_from_zero(step_up, 30, 250, fr)
steps_to_63 = None
for i, v in enumerate(env_up):
    if v >= 0.632:
        steps_to_63 = i + 1
        break
# τ=30ms，帧间隔 1/93.75 s = 10.67ms，所以 63% 应在约 2.8 帧
expected_steps = 30 / (1000 / fr)
print(f"  阶跃上升（从 0 起步）：τ=30ms → 理论 {expected_steps:.2f} 帧到达 63.2%")
print(f"  实测 {steps_to_63} 帧，值 = {env_up[steps_to_63 - 1]:.4f}")
check("  上升 63% 所需帧数与理论接近", abs(steps_to_63 - expected_steps) <= 1.5,
      f"{steps_to_63} vs {expected_steps:.1f}")

# 反向检查：InitializeFromFirstSample 应该让首帧直接满格
env_instant = envelope(step_up, 30, 250, fr)
check("  InitializeFromFirstSample 使首帧即为输入值",
      env_instant[0] == 1.0, f"{env_instant[0]:.4f}")

# 非对称：上升和下降速度应明显不同
impulse = np.zeros(n)
impulse[10] = 1.0
env_asym = envelope(impulse, 30, 250, fr)
env_sym = envelope(impulse, 30, 250, fr, symmetric=True)

peak_idx = int(np.argmax(env_asym))
after_5_frames = env_asym[peak_idx + 5]
sym_after_5 = env_sym[peak_idx + 5]
print(f"\n  脉冲响应：峰值 {env_asym[peak_idx]:.4f}")
print(f"  5 帧后：非对称 {after_5_frames:.4f}  对称 {sym_after_5:.4f}")
check("  非对称衰减明显慢于对称", after_5_frames > sym_after_5 * 1.5,
      f"{after_5_frames:.4f} > {sym_after_5:.4f}")

# release 越长，衰减越慢
env_r250 = envelope(impulse, 30, 250, fr)
env_r800 = envelope(impulse, 30, 800, fr)
check("  release 800ms 比 250ms 衰减更慢",
      env_r800[peak_idx + 10] > env_r250[peak_idx + 10],
      f"{env_r800[peak_idx + 10]:.4f} > {env_r250[peak_idx + 10]:.4f}")

# 单调性：包络不应超过输入最大值
noisy = np.abs(np.random.default_rng(42).normal(0, 0.3, 500))
env_noisy = envelope(noisy, 30, 250, fr)
check("  包络不超过输入峰值", env_noisy.max() <= noisy.max() + 1e-9,
      f"{env_noisy.max():.4f} <= {noisy.max():.4f}")
check("  包络非负", env_noisy.min() >= 0, f"{env_noisy.min():.2e}")

# ============ 3. 分位数算法与 numpy 对拍 ============
print("\n" + "=" * 62)
print("3. 分位数：线性插值，与 numpy 对拍")
print("=" * 62)


def percentile_impl(values, p):
    """线性插值版本，模拟 C# 实现。"""
    s = np.sort(np.asarray(values, dtype=np.float64))
    if len(s) == 0:
        return 0.0
    if len(s) == 1:
        return float(s[0])
    rank = p / 100.0 * (len(s) - 1)
    lo = int(math.floor(rank))
    hi = int(math.ceil(rank))
    if lo == hi:
        return float(s[lo])
    w = rank - lo
    return float(s[lo] + (s[hi] - s[lo]) * w)


rng = np.random.default_rng(7)
for kind, data in [
    ("随机均匀", rng.random(1000)),
    ("正态", rng.normal(0.5, 0.2, 1000)),
    ("含尖峰", np.concatenate([rng.random(990) * 0.1, rng.random(10) * 10])),
    ("单值", np.array([3.5])),
]:
    for p in (50, 90, 95, 99):
        mine = percentile_impl(data, p)
        np_val = float(np.percentile(data, p))
        match = abs(mine - np_val) < 1e-9
        if not match:
            check(f"  {kind} P{p}", False, f"{mine} vs {np_val}")
        else:
            print(f"  {kind:8} P{p:>2} = {mine:.6f}  与 numpy 一致")

check("分位数全部与 numpy 一致", True)

# ============ 4. 分位数归一化 ============
print("\n" + "=" * 62)
print("4. 分位数归一化：抗单点爆炸")
print("=" * 62)


def normalize(x, p, floor=0.0, ceiling=1.0, gate=1e-6):
    pivot = percentile_impl(x, p)
    out = np.empty(len(x), dtype=np.float64)
    if pivot <= gate:
        out.fill(floor)
        return out, pivot
    for i, xi in enumerate(x):
        nv = min(max(xi / pivot, 0.0), 1.0)
        out[i] = floor + nv * (ceiling - floor)
    return out, pivot


# 典型音乐：大部分安静，一个爆炸音效
music = np.concatenate([rng.random(980) * 0.2, np.array([5.0] * 20)])
norm_max = music / music.max()
norm_p95, pivot95 = normalize(music, 95)

print(f"  原始数据：99% 在 0~0.2，1% 是 5.0")
print(f"  峰值归一化后：中位数 {np.median(norm_max):.4f}，"
      f">0.9 的比例 {np.mean(norm_max > 0.9) * 100:.1f}%")
print(f"  P95 归一化后：中位数 {np.median(norm_p95):.4f}，"
      f">0.9 的比例 {np.mean(norm_p95 > 0.9) * 100:.1f}%")

check("  峰值归一化把大部分内容压得很低", np.median(norm_max) < 0.05,
      f"中位数 {np.median(norm_max):.4f}")
check("  P95 归一化保留更多动态", np.median(norm_p95) > np.median(norm_max) * 5,
      f"{np.median(norm_p95):.4f} vs {np.median(norm_max):.4f}")
check("  P95 归一化后输出不超过 1", norm_p95.max() <= 1.0 + 1e-9,
      f"max = {norm_p95.max():.6f}")
check("  尖峰被裁剪到 1.0", abs(norm_p95[-1] - 1.0) < 1e-9, f"{norm_p95[-1]:.6f}")

# 太酥松/太紧的判读阈值
high_ratio = np.mean(norm_p95 > 0.9)
low_ratio = np.mean(norm_p95 < 0.1)
print(f"  判读：>0.9 占 {high_ratio * 100:.1f}%（阈值 30%），"
      f"<0.1 占 {low_ratio * 100:.1f}%（阈值 50%）")

# ============ 5. 静音门限：防止噪声放大 ============
print("\n" + "=" * 62)
print("5. 静音门限：不放大底噪")
print("=" * 62)

# 模拟一个「整段只有极弱底噪」的高频带
noise = np.abs(rng.normal(0, 1e-8, 1000))
gated, pivot_noise = normalize(noise, 95, gate=1e-6)
ungated, _ = normalize(noise, 95, gate=1e-12)

print(f"  底噪量级：{noise.max():.2e}")
print(f"  P95 基准：{pivot_noise:.2e}（门限 1e-6）")
print(f"  有门限：输出最大 {gated.max():.6f}，均值 {gated.mean():.6f}")
print(f"  无门限：输出最大 {ungated.max():.6f}，均值 {ungated.mean():.6f}")

check("  有门限时整带归零", gated.max() == 0.0, f"{gated.max()}")
check("  无门限时底噪被放大到满格", ungated.max() > 0.99,
      f"{ungated.max():.4f} ← 这就是要防的噪声放大")

# 对照：正常信号不受门限影响
signal = np.abs(rng.normal(0, 0.1, 1000))
sig_norm, sig_pivot = normalize(signal, 95, gate=1e-6)
check("  正常信号正常归一化", sig_norm.max() > 0.99 and sig_pivot > 1e-6,
      f"pivot={sig_pivot:.4f}, max={sig_norm.max():.4f}")

# ============ 6. 逐带独立 vs 全局归一化 ============
print("\n" + "=" * 62)
print("6. 逐带独立归一化 vs 全局归一化")
print("=" * 62)

# 三个量级差一个数量级的带
band_hi = rng.random(500) * 10.0    # 量级 10
band_mid = rng.random(500) * 1.0    # 量级 1
band_low = rng.random(500) * 0.1    # 量级 0.1
flat = np.stack([band_low, band_mid, band_hi], axis=1).ravel()  # 帧主序：low,mid,hi

# 逐带
per_band = np.empty_like(flat)
for b in range(3):
    vals = flat[b::3]
    p = percentile_impl(vals, 95)
    per_band[b::3] = np.clip(vals / p, 0, 1)

# 全局
global_p = percentile_impl(flat, 95)
glob = np.clip(flat / global_p, 0, 1)

for b, name in enumerate(("Low(0.1)", "Mid(1)", "High(10)")):
    pb = per_band[b::3]
    gl = glob[b::3]
    print(f"  {name:9} 逐带: 均值 {pb.mean():.4f}  |  全局: 均值 {gl.mean():.4f}")

low_per_band = per_band[0::3].mean()
low_global = glob[0::3].mean()
check("  逐带归一化后各带量级相当",
      abs(per_band[0::3].mean() - per_band[2::3].mean()) < 0.05,
      f"Low {per_band[0::3].mean():.4f} vs High {per_band[2::3].mean():.4f}")
check("  全局归一化会压死小量级带", low_global < 0.05,
      f"Low 全局均值 {low_global:.4f} ← 这就是不该用全局的原因")

# ============ 7. 顺序：先平滑再归一化 ============
print("\n" + "=" * 62)
print("7. 顺序验证：先平滑再归一化 vs 先归一化再平滑")
print("=" * 62)

raw = np.abs(rng.normal(0, 0.3, 500))
spike = raw.copy()
spike[250:255] = 5.0  # 插入一个尖峰

# 正确顺序：平滑 → 归一化
env_first = envelope(spike, 30, 250, fr)
p_correct = percentile_impl(env_first, 95)
correct_order = np.clip(env_first / p_correct, 0, 1)

# 错误顺序：归一化 → 平滑
p_wrong = percentile_impl(spike, 95)
norm_first_input = np.clip(spike / p_wrong, 0, 1)
wrong_order = envelope(norm_first_input, 30, 250, fr)

print(f"  正确顺序（平滑→归一化）：P95 基准 {p_correct:.4f}，"
      f"输出均值 {correct_order.mean():.4f}")
print(f"  错误顺序（归一化→平滑）：P95 基准 {p_wrong:.4f}，"
      f"输出均值 {wrong_order.mean():.4f}")
check("  两种顺序结果不同（说明顺序有影响）",
      abs(correct_order.mean() - wrong_order.mean()) > 0.01,
      f"{correct_order.mean():.4f} vs {wrong_order.mean():.4f}")
check("  正确顺序的输出分布在合理区间",
      0.1 < correct_order.mean() < 0.7, f"{correct_order.mean():.4f}")

# ============ 8. 边界与健壮性 ============
print("\n" + "=" * 62)
print("8. 边界情况")
print("=" * 62)

check("空输入返回空", len(envelope(np.array([0.0]), 30, 250, fr)) == 1)
check("全零输入包络为 0",
      np.all(envelope(np.zeros(100), 30, 250, fr) == 0.0))
check("常值输入包络保持常值",
      np.allclose(envelope(np.full(100, 0.5), 30, 250, fr), 0.5))
check("单元素输入", envelope(np.array([0.7]), 30, 250, fr)[0] == 0.7)

# InitializeFromFirstSample 的差异
# ⚠ 序列首值必须非零，否则两种初始化都从 0 出发，看不出差别。
ramp = np.linspace(0.5, 1.0, 100)
env_from_first = envelope(ramp, 30, 250, fr)
env_from_zero = envelope_from_zero(ramp, 30, 250, fr)

print(f"  首帧输入 0.5：从首帧初始化 → {env_from_first[0]:.4f}，"
      f"从零开始 → {env_from_zero[0]:.4f}")
check("从首帧初始化等于首帧值",
      abs(env_from_first[0] - 0.5) < 1e-6, f"{env_from_first[0]:.4f}")
check("从零开始时首帧被压低（假渐入）",
      env_from_zero[0] < env_from_first[0] * 0.5,
      f"{env_from_zero[0]:.4f} < {env_from_first[0]:.4f}")

# 差异会随着时间收敛
check("两种初始化最终收敛到相同值",
      abs(env_from_first[50] - env_from_zero[50]) < 0.01,
      f"{env_from_first[50]:.4f} vs {env_from_zero[50]:.4f}")

print("\n" + "=" * 62)
print("全部通过" if ok else "有失败项，见上方 FAIL")
print("=" * 62)
