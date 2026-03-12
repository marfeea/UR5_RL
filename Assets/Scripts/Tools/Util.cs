using System;
using MessagePack;
using MessagePack.Resolvers;
using Newtonsoft.Json;
using UnityEngine;

public enum TerminalType
{
    None = 0,
    Success = 1,
    Timeout = 2,
    Collision = 3,
    Limited = 4,
}


/// <summary>
/// 单步输入：仅包含奖励所需的统计量。环境侧负责从Transform/IK/碰撞中提取并填入。
/// </summary>
public readonly struct RewardStepInput
{
    /// <summary>
    /// 上一步位置误差
    /// </summary>
    public readonly float dPrev;
    /// <summary>
    /// 当前位置误差
    /// </summary>
    public readonly float dCurr;
    /// <summary>
    /// 是否有上一步输入
    /// </summary>
    public readonly bool hasPrevAction;
    /// <summary>
    /// 上一步动作向量
    /// </summary>
    public readonly float[] aPrev;
    /// <summary>
    /// 当前动作向量
    /// </summary>
    public readonly float[] aCurr;
    /// <summary>
    /// 是否终结
    /// </summary>
    public readonly bool isTerminal;
    /// <summary>
    /// 终结类型
    /// </summary>
    public readonly TerminalType terminalType;
    
    /// <param name="dPrev">上一步的距离误差</param>
    /// <param name="dCurr">现在的距离误差</param>
    /// <param name="aPrev">上一步的动作向量</param>
    /// <param name="aCurr">这一步的动作向量</param>
    /// <param name="isTerminal">是否终止</param>
    /// <param name="terminalType">终止类型</param>
    /// <param name="hasPrevAction">是否有上一步</param>
    public RewardStepInput(
        float dPrev, float dCurr,
        float[] aPrev, float[] aCurr,
        bool isTerminal, TerminalType terminalType,
        bool hasPrevAction)
    {
        this.dPrev = dPrev;
        this.dCurr = dCurr;
        this.aPrev = aPrev;
        this.aCurr = aCurr;
        this.isTerminal = isTerminal;
        this.terminalType = terminalType;
        this.hasPrevAction = hasPrevAction;
    }
}

/// <summary>
/// 奖励函数参数（完全可配置，不依赖环境实现）
/// r = wPos*exp(-k*d) + wDelta*(dPrev-dCurr) - wAct*||a||^2 - wJit*||a-aPrev||^2 - stepPenalty (+ terminal bonus)
/// </summary>
[Serializable]
public struct RewardConfig
{
    public float wPos;        // w_p
    public float kPos;        // k
    public float wDelta;      // w_Δ
    public float wAct;        // w_a
    public float wJitter;     // w_j
    public float stepPenalty; // η (注意这里用正数存，计算时减去)

    public float successBonus;   // R_s
    public float timeoutPenalty; // R_to (正数存，计算时减去)
    public float collisionPenalty; // R_c (正数存，计算时减去)

    public float successEps; // ε，用于环境侧或计算器侧判断成功（两种都可）
}

public static class Util
{
    private static readonly MessagePackSerializerOptions MpOptions =
        MessagePackSerializerOptions.Standard.WithResolver(TypelessContractlessStandardResolver.Instance);
    public static T DeepClone<T>(T source)
    {
        if (source == null) return default;
        var json = JsonConvert.SerializeObject(source);
        return JsonConvert.DeserializeObject<T>(json);
    }
    
    /// <summary>
    /// 返回python客户端需要的image信息
    /// </summary>
    public static byte[] Capture3AndPack(byte[][] pics)
    {
        // 打包成单个 byte[]
        return MessagePackSerializer.Serialize(pics, MpOptions);
    }
    
    
    public static string MatrixToString(Matrix4x4 m, string name = "Matrix")
    {
        return
            $"{name} =\n" +
            $"[{m.m00,8:F4} {m.m01,8:F4} {m.m02,8:F4} {m.m03,8:F4}]\n" +
            $"[{m.m10,8:F4} {m.m11,8:F4} {m.m12,8:F4} {m.m13,8:F4}]\n" +
            $"[{m.m20,8:F4} {m.m21,8:F4} {m.m22,8:F4} {m.m23,8:F4}]\n" +
            $"[{m.m30,8:F4} {m.m31,8:F4} {m.m32,8:F4} {m.m33,8:F4}]";
    }
    
    public static Vector3[] GetInverse(Vector2 D, float LAB, float LAD)
    {
        float r = D.magnitude;
        if (r < 1e-8f)
        {
            // OD长度为0时，AB/AD方向均不可定义
            return new[]
            {
                new Vector3(0f, 0f, LAB),
                new Vector3(0f, 0f, LAD)
            };
        }

        // 变量含义：u 为 OD 的单位方向
        Vector2 u = D / r;

        // [0] B -> A：与 OD 反向（因为 A->B 沿 OD，同理 B->A 反向）
        Vector2 dirBA = -u;

        // [1] A -> D：与 OD 垂直。这里固定取“顺时针90°”方向
        // 变量含义：cw90(u) = (u.y, -u.x)
        Vector2 dirAD = new Vector2(u.y, -u.x);

        return new[]
        {
            new Vector3(dirBA.x, dirBA.y, LAB),
            new Vector3(dirAD.x, dirAD.y, LAD)
        };
    }
    
    /// <summary>
    /// 计算奖励值
    /// </summary>
    public static float ComputeReward(in RewardStepInput x, in RewardConfig cfg)
    {
        // 1) 任务进度
        // 位置奖励，wPos权重，dCurr位置误差，误差越大奖励越小
        float rPos = cfg.wPos * MathF.Exp(- cfg.kPos * x.dCurr);
        // 位置误差变大则惩罚
        float rDelta = cfg.wDelta * (x.dPrev - x.dCurr);

        // 2) 运动质量
        // 动作幅度
        float actNorm2 = L2NormSquared(x.aCurr);
        // 两个动作向量的移动相似程度
        float jitterNorm2 = L2NormSquaredDiff(x.aCurr, x.aPrev, x.hasPrevAction);

        
        // 动作幅度越大越惩罚 感觉完全不合理，会惩罚动作幅度，导致变成懒比
        float rAct = -cfg.wAct * actNorm2;
        // 动作相似度幅度越大越惩罚，抖动的定义完全错误
        float rJit = -cfg.wJitter * jitterNorm2;
        // 动作步数惩罚，完全线性相关是否合理？
        float rStep = -cfg.stepPenalty;

        float r = rPos + rDelta + rAct + rJit + rStep;

        // 3) 终止事件（额外加成/惩罚）
        if (x.isTerminal)
        {
            switch (x.terminalType)
            {
                case TerminalType.Success:
                    r += cfg.successBonus;
                    break;
                case TerminalType.Timeout:
                    r -= cfg.timeoutPenalty;
                    break;
                case TerminalType.Collision:
                    r -= cfg.collisionPenalty;
                    break;
            }
        }
        
        Debug.Log(
            "=========== 奖励计算调试信息 ===========\n" +
            $"当前距离 dCurr: {x.dCurr}\n" +
            $"上一步距离 dPrev: {x.dPrev}\n" +
            // $"是否存在上一动作 hasPrevAction: {x.hasPrevAction}\n" +
            // $"当前动作平方范数 ||aCurr||^2: {L2NormSquared(x.aCurr)}\n" +
            // $"动作差平方范数 ||aCurr-aPrev||^2: {L2NormSquaredDiff(x.aCurr, x.aPrev, x.hasPrevAction)}\n" +
            // $"是否终止 isTerminal: {x.isTerminal}\n" +
            // $"终止类型 terminalType: {x.terminalType}\n" +
            "========================================"
        );
        
        // Debug.Log(
        //     "===== 本步奖励分解 =====\n" +
        //     $"位置奖励 rPos: {rPos}\n" +
        //     $"进度差分奖励 rDelta: {rDelta}\n" +
        //     $"动作幅度惩罚 rAct: {rAct}\n" +
        //     $"动作抖动惩罚 rJit: {rJit}\n" +
        //     $"步长惩罚 rStep: {rStep}\n" +
        //     $"终止事件修正: {(x.isTerminal ? x.terminalType.ToString() : "无")}\n" +
        //     $"本步总奖励 r: {r}\n" +
        //     "======================="
        // );

        return r;
    }
    
    

    /// <summary>
    /// 返回向量模长的平方
    /// </summary>
    private static float L2NormSquared(float[] v)
    {
        if (v == null || v.Length == 0) return 0f;
        float s = 0f;
        for (int i = 0; i < v.Length; i++) s += v[i] * v[i];
        return s;
    }

    /// <summary>
    /// 计算抖动
    /// </summary>
    private static float L2NormSquaredDiff(float[] prev, float[] curr, bool hasPrevAction)
    {
        if (!hasPrevAction) return 0f;      
        if (prev == null || prev.Length == 0) return 0f;
        if (curr == null || curr.Length != prev.Length)
        {
            // 若没有上一动作或维度不一致：将抖动视为相对0向量（等价于||a||^2）
            return L2NormSquared(prev);
        }

        float s = 0f;
        for (int i = 0; i < prev.Length; i++)
        {
            float d = prev[i] - curr[i];
            s += d * d;
        }
        return s;
    }

}