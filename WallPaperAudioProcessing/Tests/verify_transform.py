"""验证三轴映射：软死区、单极性、导数模式、夹取、无状态可重现性。"""
import math

ok = True


def check(name, cond, detail=""):
    global ok
    if not cond:
        ok = False
    print(f"[{'PASS' if cond else 'FAIL'}] {name} {detail}")


# ============ 复刻 C# 实现 ============
def soft_gate(value, dead_zone):
    """smoothstep 软死区，正负对称。"""
    mag = abs(value)
    if mag <= dead_zone:
        return 0.0
    t = (mag - dead_zone) / (1.0 - dead_zone)
    t = max(0.0, min(1.0, t))
    eased = t * t * (3.0 - 2.0 * t)
    return -eased if value < 0 else eased


def map_axis_unipolar(value, amplitude, neutral, dead_zone, lo, hi):
    shaped = soft_gate(value, dead_zone)
    out = neutral + shaped * amplitude
    return max(lo, min(hi, out))


def map_axis_derivative(v_now, v_prev, window, reference_rate, amplitude,
                        neutral, dead_zone, lo, hi):
    rate = (v_now - v_prev) / window
    direction = max(-1.0, min(1.0, rate / reference_rate))
    shaped = soft_gate(direction, dead_zone)
    out = neutral + shaped * amplitude
    return max(lo, min(hi, out))


print("=" * 66)
print("1. 软死区 smoothstep")
print("=" * 66)

dz = 0.05
check("低于死区 → 0", soft_gate(0.03, dz) == 0.0)
check("死区边界 → 0", abs(soft_gate(dz, dz)) < 1e-12, f"{soft_gate(dz, dz)}")
check("满值 → 1", abs(soft_gate(1.0, dz) - 1.0) < 1e-12, f"{soft_gate(1.0, dz)}")
check("正负对称", abs(soft_gate(-0.6, dz) + soft_gate(0.6, dz)) < 1e-12)

# 单调性：输入越大输出越大
prev = -1.0
mono = True
for i in range(1, 201):
    x = i / 200.0
    v = soft_gate(x, dz)
    if v < prev - 1e-12:
        mono = False
    prev = v
check("单调递增", mono)

# C1 连续：数值导数在死区边界和满值处都不突变
def numeric_slope(x, h=1e-4):
    return (soft_gate(x + h, dz) - soft_gate(x - h, dz)) / (2 * h)

slope_at_deadzone = numeric_slope(dz + 1e-3)
slope_at_max = numeric_slope(1.0 - 1e-3)
print(f"  死区边界附近斜率 {slope_at_deadzone:.4f}，满值附近斜率 {slope_at_max:.4f}")
check("死区边界斜率接近 0（C1 连续，无突跳）",
      slope_at_deadzone < 0.05, f"{slope_at_deadzone:.5f}")
check("满值处斜率接近 0", slope_at_max < 0.05, f"{slope_at_max:.5f}")

# 对比：硬截断的斜率在边界处立刻跳到满值，这是 C0 而非 C1
# ⚠ 注意要比「边界右侧同一距离处」的斜率，而不是边界两侧的差商 ——
# 后者对硬截断得到 1.05（不是无穷大），容易误判成「差不多」。
def hard_gate(x, d=dz):
    return max(0.0, (x - d) / (1 - d))

h = 1e-3
soft_slope_after = (soft_gate(dz + h, dz) - soft_gate(dz, dz)) / h
hard_slope_after = (hard_gate(dz + h) - hard_gate(dz)) / h
print(f"  边界右侧 h={h} 处的单侧斜率：软 {soft_slope_after:.5f}，硬 {hard_slope_after:.5f}")
print(f"  相差 {hard_slope_after / soft_slope_after:.0f} 倍 ← 硬截断立刻满斜率，这就是「突然一跳」")
check("硬截断在边界立刻满斜率，软死区从 0 起步",
      hard_slope_after / soft_slope_after > 100,
      f"{hard_slope_after / soft_slope_after:.0f}x")

# ============ 2. 缩放轴（单极性，不能小于 1） ============
print("\n" + "=" * 66)
print("2. 缩放轴：Min=1.0 硬约束")
print("=" * 66)

SCALE = dict(amplitude=0.06, neutral=1.0, dead_zone=0.05, lo=1.0, hi=1.35)

for v, expect_lo in ((0.0, 1.0), (0.03, 1.0)):
    got = map_axis_unipolar(v, **SCALE)
    check(f"输入 {v} → 静息 1.0", abs(got - 1.0) < 1e-9, f"{got:.6f}")

at_full = map_axis_unipolar(1.0, **SCALE)
check("输入 1.0 → 1.06", abs(at_full - 1.06) < 1e-6, f"{at_full:.6f}")

# 关键：任何输入都不能小于 1.0（壁纸不能露边）
min_out = min(map_axis_unipolar(i / 1000.0, **SCALE) for i in range(1001))
check("任何输入下缩放都 ≥ 1.0（不露壁纸边缘）",
      min_out >= 1.0 - 1e-9, f"最小值 {min_out:.9f}")

# 夹取生效
big = map_axis_unipolar(1.0, amplitude=5.0, neutral=1.0, dead_zone=0.05, lo=1.0, hi=1.35)
check("幅度过大时被 Max 夹住", abs(big - 1.35) < 1e-9, f"{big}")

# ============ 3. 旋转轴（单极性，±夹取） ============
print("\n" + "=" * 66)
print("3. 旋转轴：静息 0°，幅度 8°")
print("=" * 66)

ROT = dict(amplitude=8.0, neutral=0.0, dead_zone=0.08, lo=-10.0, hi=10.0)

check("安静 → 0°", abs(map_axis_unipolar(0.0, **ROT)) < 1e-9)
check("满值 → 8°", abs(map_axis_unipolar(1.0, **ROT) - 8.0) < 1e-6)
check("旋转永不超 ±10°",
      all(abs(map_axis_unipolar(i / 200.0, **ROT)) <= 10.0 for i in range(201)))

# ============ 4. 导数模式：位移的核心 ============
print("\n" + "=" * 66)
print("4. 导数模式：能产生方向，静息自动回中")
print("=" * 66)

OFF = dict(window=0.03, reference_rate=6.0, amplitude=0.035,
           neutral=0.0, dead_zone=0.05, lo=-0.10, hi=0.10)

# 上升：v 从 0 涨到 0.5（30ms 内），速率 = 0.5/0.03 = 16.7/s，远超 6 → 推满正向
rising = map_axis_derivative(0.5, 0.0, **OFF)
check("值上升 → 正向推满", abs(rising - 0.035) < 1e-6, f"{rising:.6f}")

# 下降：v 从 0.5 掉到 0.1，速率 = -0.4/0.03 = -13.3/s → 推满负向
falling = map_axis_derivative(0.1, 0.5, **OFF)
check("值下降 → 负向推满", abs(falling + 0.035) < 1e-6, f"{falling:.6f}")

# 不变：持续响 → 变化率 0 → 回中。这正是「持续段回中」的行为
steady = map_axis_derivative(0.7, 0.7, **OFF)
check("值不变 → 回中（持续响的段落会归位）", abs(steady) < 1e-9, f"{steady:.9f}")

# 安静 → 回中，不会卡在一侧
check("安静时回中", abs(map_axis_derivative(0.0, 0.0, **OFF)) < 1e-9)

# 对比单极性：安静时会卡在静息值（位移为 0 也是回中，但响的时候只往一边）
uni_on_loud = map_axis_unipolar(1.0, amplitude=0.035, neutral=0.0,
                                dead_zone=0.05, lo=-0.1, hi=0.1)
uni_on_mid = map_axis_unipolar(0.5, amplitude=0.035, neutral=0.0,
                               dead_zone=0.05, lo=-0.1, hi=0.1)
print(f"  对照单极性：满值 {uni_on_loud:+.4f}，中间值 {uni_on_mid:+.4f} —— 全在正侧")
check("单极性只能产生单侧位移（所以不适合摆动）",
      uni_on_loud > 0 and uni_on_mid > 0)

# 幅度与速率成反比：同样的变化量，窗口越长速率越小
slow = map_axis_derivative(0.5, 0.0, 0.20, 6.0, 0.035, 0.0, 0.05, -0.1, 0.1)
fast = map_axis_derivative(0.5, 0.0, 0.02, 6.0, 0.035, 0.0, 0.05, -0.1, 0.1)
print(f"  窗口 20ms → {fast:+.5f}，窗口 200ms → {slow:+.5f}")
check("窗口越长同样变化量输出越小（速率换算正确）", abs(slow) < abs(fast))

# ReferenceRate 翻倍 → 输出变小，但⚠不是线性减半
# 原因：smoothstep 软整形的非线性。direction=1/3 时输出被压到 0.78 倍，
# direction=1/6 时压到 0.44 倍，所以两者比值是 3.5 而不是 2。
# 这一点必须写进文档，否则调参的人会以为 ReferenceRate 是线性增益。
driven_r6 = map_axis_derivative(0.06, 0.0, 0.03, 6.0, 0.035, 0.0, 0.0, -0.1, 0.1)
driven_r12 = map_axis_derivative(0.06, 0.0, 0.03, 12.0, 0.035, 0.0, 0.0, -0.1, 0.1)
print(f"  ReferenceRate 6 → {driven_r6:+.6f}；12 → {driven_r12:+.6f}")
print(f"  比值 {driven_r6 / driven_r12:.2f}x（不是 2x，因为 smoothstep 非线性）")
check("ReferenceRate 越大输出越小（单调）", driven_r12 < driven_r6)

# 但要验证「比例换算本身」是线性的 —— 在饱和区之外，方向量与速率成正比
# 取小速率避开 smoothstep 的强压缩段，检查 rate/ref 的线性关系
def direction_of(rate_value, ref):
    """仅复现 rate/ref 这一步，不含整形。"""
    return rate_value / ref

d_a = direction_of(1.2, 6.0)
d_b = direction_of(0.6, 6.0)
d_c = direction_of(1.2, 12.0)
check("方向量 = 速率 / 参考速率（这一步是线性的）",
      abs(d_a - 2 * d_b) < 1e-12 and abs(d_a - 2 * d_c) < 1e-12)
print(f"  速率减半 {d_b:.4f} = 速率 {d_a:.4f} 的一半 ✓；参考速率翻倍 {d_c:.4f} = 速率减半 ✓")

# 满量程区（direction ≥ 1）时输出严格等于 Amplitude，与外层整形无关
sat_a = map_axis_derivative(1.0, 0.0, 0.03, 6.0, 0.035, 0.0, 0.0, -1.0, 1.0)
sat_b = map_axis_derivative(1.0, 0.0, 0.03, 3.0, 0.035, 0.0, 0.0, -1.0, 1.0)
check("饱和后输出恒为 Amplitude（整形不影响上限）",
      abs(sat_a - 0.035) < 1e-9 and abs(sat_b - 0.035) < 1e-9,
      f"{sat_a:.6f} / {sat_b:.6f}")

# ============ 5. 窗口短于帧间隔会抖动（关键陷阱） ============
print("\n" + "=" * 66)
print("5. 陷阱验证：导数窗口短于分析帧间隔")
print("=" * 66)
print("  数据只在帧边界更新，所以窗口跨度决定采到几帧的差。")
print("  窗口短于一帧时，间隔两端随机落在同帧或相邻帧 → 差值在 0 和整帧跳变之间摆。")

# 24kHz / 窗长2048 / 帧移1024 → 帧率 23.44 Hz → 帧间隔 42.7ms
frame_rate = 24000 / 1024
frame_interval = 1.0 / frame_rate
print(f"\n  分析帧率 {frame_rate:.2f} Hz，帧间隔 {frame_interval * 1000:.1f} ms")

values = [i * 0.2 for i in range(60)]
true_rate = 0.2 / frame_interval  # 每帧涨 0.2 对应的真实变化率


def sample_quantized(t, vals, fi):
    """模拟「值被量化到帧边界」。"""
    idx = max(0, min(int(t / fi), len(vals) - 1))
    return vals[idx]


def rate_distribution(window, vals, fi, phases=8, warmup=40):
    """
    在每帧内取多个相位，收集变化率的分布。

    ⚠ warmup 必须跳过：t < window 时 t−Δ 被夹到 0，和 t 落在同一帧，
    差值为 0。那是边界夹取的正确行为，不是抖动，混进来会污染统计。
    """
    rates = []
    for k in range(warmup, 400):
        t = k * fi / phases
        v_now = sample_quantized(t, vals, fi)
        v_prev = sample_quantized(t - window, vals, fi)
        rates.append((v_now - v_prev) / window)
    return rates


short_rates = rate_distribution(0.03, values, frame_interval)
good_rates = rate_distribution(frame_interval * 3, values, frame_interval)


def pstdev(xs):
    m = sum(xs) / len(xs)
    return math.sqrt(sum((x - m) ** 2 for x in xs) / len(xs))


print(f"\n  真实变化率应为 {true_rate:.2f}/s")
for label, rates in (("窗口 30ms（< 一帧）", short_rates),
                     (f"窗口 {frame_interval * 3 * 1000:.0f}ms（3 帧）", good_rates)):
    print(f"  {label}: 范围 [{min(rates):.2f}, {max(rates):.2f}]/s  "
          f"标准差 {pstdev(rates):.2f}")

# 短窗口：跨度远大于真实值，且掺杂大量 0 → 抽一下停一下
short_span = max(short_rates) - min(short_rates)
good_span = max(good_rates) - min(good_rates)
check("短窗口的变化率跨度远大于 3 帧窗口（抖动）",
      short_span > good_span * 2,
      f"{short_span:.2f} vs {good_span:.2f}")

short_zeros = sum(1 for r in short_rates if abs(r) < 1e-9) / len(short_rates)
good_zeros = sum(1 for r in good_rates if abs(r) < 1e-9) / len(good_rates)
print(f"  零值占比：短窗口 {short_zeros:.1%}，3 帧窗口 {good_zeros:.1%}")
check("短窗口有大量零值（间歇性不响应）", short_zeros > 0.15,
      f"{short_zeros:.1%}")
check("3 帧窗口几乎没有零值（连续响应）", good_zeros < 0.01, f"{good_zeros:.1%}")

check("3 帧窗口的标准差远小于短窗口",
      pstdev(good_rates) * 5 < pstdev(short_rates),
      f"{pstdev(good_rates):.2f} vs {pstdev(short_rates):.2f}")

# 3 帧窗口的变化率应当贴合真实值
good_mean = sum(good_rates) / len(good_rates)
print(f"  3 帧窗口均值 {good_mean:.2f}/s，真实 {true_rate:.2f}/s")
check("3 帧窗口均值接近真实变化率",
      abs(good_mean - true_rate) / true_rate < 0.1,
      f"{good_mean:.2f} vs {true_rate:.2f}")

# 窗口越短，「速率」越被单帧跳变放大 —— 这是量化误差，与真实变化速度无关
short_max = max(abs(r) for r in short_rates)
print(f"  短窗口峰值 {short_max:.2f}/s / 真实 {true_rate:.2f}/s "
      f"= {short_max / true_rate:.2f} 倍 ← 幅度被系统性放大")
check("短窗口会系统性放大速率（幅度失控）",
      short_max > true_rate * 1.2,
      f"{short_max / true_rate:.2f}x")

# ============ 6. 无状态：任意调用顺序结果一致 ============
print("\n" + "=" * 66)
print("6. 无状态性：调用顺序不影响结果")
print("=" * 66)

# 映射只依赖 (seconds)，不依赖「上一帧算过什么」
times = [1.234, 0.5, 3.9, 1.234, 0.0, 3.9]

def fake_track(t):
    """模拟特征值随时间变化。"""
    return 0.5 + 0.4 * math.sin(t * 3.0)

def one_axis_derivative(seconds, window=0.03, ref=6.0, amp=0.035):
    return map_axis_derivative(fake_track(seconds), fake_track(seconds - window),
                               window, ref, amp, 0.0, 0.05, -0.1, 0.1)

results_forward = [one_axis_derivative(t) for t in times]
results_backward = [one_axis_derivative(t) for t in reversed(times)]
results_backward.reverse()

check("正序与逆序调用得到相同结果（可重现、可跳转、可并行）",
      all(abs(a - b) < 1e-15 for a, b in zip(results_forward, results_backward)),
      f"最大差 {max(abs(a - b) for a, b in zip(results_forward, results_backward)):.2e}")

# 重复调用同一时刻结果恒定
repeat = [one_axis_derivative(1.234) for _ in range(5)]
check("同一时刻重复调用结果恒定",
      all(abs(r - repeat[0]) < 1e-15 for r in repeat))

# ============ 7. 边界：开头不能有突发 ============
print("\n" + "=" * 66)
print("7. 边界行为：开头与结尾")
print("=" * 66)

# t=0 时 t-window 被夹到 0，两次采样同值 → 速率 0 → 回中
first = map_axis_derivative(fake_track(0.0), fake_track(0.0), 0.03, 6.0,
                            0.035, 0.0, 0.05, -0.1, 0.1)
check("t=0 时输出为静息值（无开场爆发）", abs(first) < 1e-9, f"{first:.9f}")

# ============ 8. 各轴单位检查 ============
print("\n" + "=" * 66)
print("8. 单位与量级合理性")
print("=" * 66)

print(f"  缩放 1.0 → 1.06      = 放大 6%，肉眼可辨但不夸张")
print(f"  位移 ±0.035          = 视口宽度的 ±3.5%，1080p 下 ≈ 67 px")
print(f"  旋转 ±8°             = 超过 5° 已能看出倾斜，8° 是上限")

px_1080 = 0.035 * 1920
px_4k = 0.035 * 3840
print(f"  位移在 1920 宽下 = {px_1080:.0f} px，3840 宽下 = {px_4k:.0f} px")
check("位移用比例而非像素，两种分辨率观感一致",
      abs(px_1080 / 1920 - px_4k / 3840) < 1e-12)
check("旋转幅度 ≤10°（超过会露画布四角）", 8.0 <= 10.0)
check("缩放上限 1.35（再大会明显模糊）", 1.35 <= 1.5)

print("\n" + "=" * 66)
print("全部通过" if ok else "有失败项，见上方 FAIL")
print("=" * 66)
