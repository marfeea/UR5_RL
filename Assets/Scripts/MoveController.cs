using System.Collections.Generic;
using Unity.VisualScripting;
using UnityEngine;

namespace DefaultNamespace {
    public class MoveController :MonoBehaviour {
        //私有数据字段
        private bool _isMoving = false;
        private Queue<string> _commandQueue = new Queue<string>();
        private bool _isReseted = true;
        private bool _isTerminal = false;
        private TerminalType _terminalType = TerminalType.None;
        
        public float[] prevAction = new []{0f,0f,0f};
        public float prevDistance = 0;
        public float[] currAction = new []{0f,0f,0f};
        public float currDistance = 0;
        public int steps = 0;
        
        //序列化字段
        
        // Unity中DH点位
        public DHParas[] DhParas;
        public bool IsMoving => _isMoving;
        
        /// <summary>
        /// 七个DH坐标点
        /// </summary>
        public DHPointMark[] DhPointMarks = new DHPointMark[7];
        
        /// <summary>
        /// 工具坐标系的位置
        /// </summary>
        public GameObject ToolCordinate;
        /// <summary>
        /// 任务目标点的位置
        /// </summary>
        public GameObject TaskDestinationNode;
        /// <summary>
        /// 逆解目标点的位置
        /// </summary>
        public GameObject DestinationNode;
        /// <summary>
        /// 重置时逆解目标点的位置
        /// </summary>
        public GameObject DestinationStart;
        public GameObject baseNode;
        public bool needProcess = false;
        public bool isCollision = false;
        public float distanceStandard = 0.005f;
        public int stepStandard = 30;
        
        //属性
        public bool isTerminal => _isTerminal;
        
        //测试字段
        public ForwardMark forwardMark;
        
        
        private void InitialDHPoints() {
            // var str = "";
            for (int i = 0; i < 7; i++) {
                DhPointMarks[i] = GameObject.Find("DHPoint" + i).GetComponent<DHPointMark>();
                // if (i != 0) {
                //     str += $"\n{i} {DhPointMarks[i].transform.position - DhPointMarks[i - 1].transform.position}";
                // }
            }

            DhParas = Util.DeepClone(ConstData.AuboE5DhParas);
        }

        private void InitialColliders()
        {
            var colliders = GetComponentsInChildren<MeshCollider>();
            foreach (var go in colliders)
            {
                var entity = go.GetComponent<ColliderEntity>() ?? go.AddComponent<ColliderEntity>();
                entity.controller = this;
            }
        }


        private void Start() {
            Debug.Log("RobotModule:" + "已设置运动参数");
            InitialDHPoints();
            InitialColliders();
            ResetAll();
        }
        
        
#region IK 逆向运动学相关代码

        /// <summary>
        /// 计算逆运动学并反馈到DHMark参数中
        /// </summary>
        public bool CalculateDownIK(Vector3 dhTargetPosition)
        {
            // 约束：DhParas[4].theta 固定 90
            const float THETA4_FIXED = 90f;

            // DH参数
            float d6 = DhParas[5].d;
            float d5 = DhParas[4].d;
            float d4 = DhParas[3].d;

            // 目标姿态：工具向下（z6 = -Z0），yaw 取目标在XY平面的方向（避免总偏一侧）
            float yawDeg = Mathf.Atan2(dhTargetPosition.y, dhTargetPosition.x) * Mathf.Rad2Deg;
            Matrix4x4 R0_6 = BuildDownRotationMatrix_DH(yawDeg); // right-handed in DH math

            Vector3 z6_world = (R0_6.MultiplyVector(Vector3.forward)).normalized; // z6 in base(DH)

            Vector3 P6 = dhTargetPosition;
            Vector3 P5 = P6 - z6_world * d6;

            
            // P5求解P3
            var trans = Util.GetInverse(new Vector2(P5.x,P5.y),d5,d4);

            var trans5_4 = trans[0];
            var trans4_3 = trans[1];

            var P4 = P5 + new Vector3(trans5_4.x, trans5_4.y, 0) * d5;
            var P3 = P4 - new Vector3(trans4_3.x, trans4_3.y, 0) * d4;

            // 用 P3 解前三轴（两解择优：有效 + 连续）
            bool ok = SolveFirst3_FromPoint(P3, out float a0, out float a1, out float a2);
            if (!ok)
            {
                ResetArmToInit();
                return false;
            }

            // 连续性选择：离当前角度更近的解优先
            // float costA = ok ? AngleCost(a0, a1, a2) : float.PositiveInfinity;
            // float costB = okB ? AngleCost(b0, b1, b2) : float.PositiveInfinity;

            float th0, th1, th2;
            th0 = a0; th1 = a1; th2 = a2; 

            DhParas[0].theta = th0;
            DhParas[1].theta = th1;
            DhParas[2].theta = th2;

            // 7) 后三轴：由目标“向下”姿态反推，强制 theta4=90
            Matrix4x4 R0_3 = CalculateCumulativeRotation(th0, th1, th2);
            Matrix4x4 R3_6 = R0_3.inverse * R0_6;

            Vector3 eulerZYZ = ExtractZYZEulerFromMatrix(R3_6);

            DhParas[3].theta = eulerZYZ.x;
            DhParas[4].theta = THETA4_FIXED;
            DhParas[5].theta = eulerZYZ.z;

            return true;

            // ============= helpers =============

            float AngleCost(float t0, float t1_, float t2_)
            {
                // wrap到[-180,180]再算差，避免360跳变
                float d0 = Mathf.DeltaAngle(DhParas[0].theta, t0);
                float d1 = Mathf.DeltaAngle(DhParas[1].theta, t1_);
                float d2 = Mathf.DeltaAngle(DhParas[2].theta, t2_);
                return d0*d0 + d1*d1 + d2*d2;
            }

            Matrix4x4 BuildDownRotationMatrix_DH(float yaw)
            {
                // z向下
                Vector3 z = Vector3.back;

                // yaw 绕 +Z
                Vector3 x0 = Quaternion.AngleAxis(yaw, Vector3.forward) * Vector3.right;
                Vector3 x = (x0 - Vector3.Dot(x0, z) * z).normalized;
                if (x.sqrMagnitude < 1e-8f) x = Vector3.right;

                Vector3 y = Vector3.Cross(z, x).normalized;

                Matrix4x4 R = Matrix4x4.identity;
                R.SetColumn(0, new Vector4(x.x, x.y, x.z, 0));
                R.SetColumn(1, new Vector4(y.x, y.y, y.z, 0));
                R.SetColumn(2, new Vector4(z.x, z.y, z.z, 0));
                return R;
            }

            Matrix4x4 GetDHRotationOnly(DHParas dh, float thetaOverride)
            {
                float θ = thetaOverride * Mathf.Deg2Rad;
                float α = dh.alpha * Mathf.Deg2Rad;

                float cθ = Mathf.Cos(θ), sθ = Mathf.Sin(θ);
                float cα = Mathf.Cos(α), sα = Mathf.Sin(α);

                Matrix4x4 R = Matrix4x4.identity;
                R[0,0] =  cθ;        R[0,1] = -sθ*cα;     R[0,2] =  sθ*sα;
                R[1,0] =  sθ;        R[1,1] =  cθ*cα;     R[1,2] = -cθ*sα;
                R[2,0] =  0f;        R[2,1] =  sα;        R[2,2] =  cα;
                return R;
            }

            Matrix4x4 CalculateCumulativeRotation(float theta1_, float theta2_, float theta3_)
            {
                Matrix4x4 T0_1 = GetDHRotation(new DHParas { a = DhParas[0].a, alpha = DhParas[0].alpha, d = DhParas[0].d, theta = theta1_ });
                Matrix4x4 T1_2 = GetDHRotation(new DHParas { a = DhParas[1].a, alpha = DhParas[1].alpha, d = DhParas[1].d, theta = theta2_ });
                Matrix4x4 T2_3 = GetDHRotation(new DHParas { a = DhParas[2].a, alpha = DhParas[2].alpha, d = DhParas[2].d, theta = theta3_ });
                return T0_1 * T1_2 * T2_3;
            }

            Matrix4x4 GetDHRotation(DHParas dh)
            {
                float θ = dh.theta * Mathf.Deg2Rad;
                float α = dh.alpha * Mathf.Deg2Rad;

                float cθ = Mathf.Cos(θ),  sθ = Mathf.Sin(θ);
                float cα = Mathf.Cos(α),  sα = Mathf.Sin(α);

                var R = Matrix4x4.identity;
                R[0,0] =  cθ;        R[0,1] = -sθ * cα;   R[0,2] =  sθ * sα;
                R[1,0] =  sθ;        R[1,1] =  cθ * cα;   R[1,2] = -cθ * sα;
                R[2,0] =  0f;        R[2,1] =  sα;        R[2,2] =  cα;
                return R;
            }

            Vector3 ExtractZYZEulerFromMatrix(Matrix4x4 R)
            {
                float r13 = R[0, 2];
                float r23 = R[1, 2];
                float r33 = R[2, 2];
                float r31 = R[2, 0];
                float r32 = R[2, 1];

                float theta = Mathf.Acos(Mathf.Clamp(r33, -1f, 1f));
                float phi, psi;

                if (Mathf.Abs(Mathf.Sin(theta)) < 1e-6f)
                {
                    phi = Mathf.Atan2(R[1, 0], R[0, 0]);
                    psi = 0f;
                    if (theta > Mathf.PI/2) phi = Mathf.Atan2(-R[1, 0], -R[0, 0]);
                }
                else
                {
                    phi = Mathf.Atan2(r23, r13);
                    psi = Mathf.Atan2(r32, -r31);
                }

                return new Vector3(
                    WrapAngle(Mathf.Rad2Deg * phi),
                    WrapAngle(Mathf.Rad2Deg * theta),
                    WrapAngle(Mathf.Rad2Deg * psi)
                );
            }

            float WrapAngle(float angle)
            {
                angle %= 360f;
                return angle < 0 ? angle + 360f : angle;
            }

            bool SolveFirst3_FromPoint(Vector3 p, out float th0_, out float th1_, out float th2_)
            {
                // 复用你原 CalculateInverseKinematics 的前三轴几何结构
                th0_ = th1_ = th2_ = 0f;

                th0_ = Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg;

                float L_xy = new Vector2(p.x, p.y).magnitude;
                float L = Mathf.Sqrt(L_xy * L_xy + Mathf.Pow(p.z - DhParas[0].d, 2));

                float a2 = DhParas[1].a;
                float a3 = DhParas[2].a;

                float cosT3 = (a2 * a2 + a3 * a3 - L * L) / (2 * a2 * a3);
                if (cosT3 < -1f || cosT3 > 1f) return false;

                float t3 = Mathf.Acos(cosT3) * Mathf.Rad2Deg;
                th2_ = -Mathf.Abs(t3 - 180f);

                float alpha = Mathf.Atan2(p.z - DhParas[0].d, L_xy);
                float cosB = (a2 * a2 + L * L - a3 * a3) / (2 * a2 * L);
                if (cosB < -1f || cosB > 1f) return false;

                float beta = Mathf.Acos(cosB);
                th1_ = (alpha + beta) * Mathf.Rad2Deg;

                if (float.IsNaN(th0_) || float.IsNaN(th1_) || float.IsNaN(th2_)) return false;
                return true;
            }
        }
        
        // /// <summary>
        // /// 应用逆运动学,暂时弃用
        // /// </summary>
        // public void ApplicateIK() {
        //     //todo 之后记得改输入，需要可以提供输入
        //     var target = DhPointMarks[6].transform.position - DhPointMarks[0].transform.position;
        //     
        //     //更改为DH坐标系的输入
        //     // Unity中Z的负轴为DH中的X正轴，X的正轴为Y的正轴，Y的正轴为Z的正轴
        //     var input = new Vector3(-target.z, target.x, target.y);
        //     
        //     if (!CalculateDownIK(input)) {
        //         return;
        //     }
        //     
        //     // if (!CalculateInverseKinematics(input, Quaternion.Euler(0,0,0))) {
        //     //     return;
        //     // }
        //     
        //     for (var i = DhParas.Length - 1; i >= 0; i--) {
        //         DhPointMarks[i].Turn(DhParas[i].theta);
        //     }
        //     UpdateHistory($"Drag To: {DhPointMarks[6].transform.position}");
        //     
        //     //打印前向结果作为对比
        //     var forwardres = CalculateForwardKinematics();
        //     // UpdateArmGUIInfo();
        // }
        
        /// <summary>
        /// 应用增量逆向运动学，更新action和distance
        /// </summary>
        public void ModifyDH(Vector3 delta)
        {
            DestinationNode.transform.position += delta;
            var target = DestinationNode.transform.position - DhPointMarks[0].transform.position;
            //更改为DH坐标系的输入
            // Unity中Z的负轴为DH中的X正轴，X的正轴为Y的正轴，Y的正轴为Z的正轴
            var input = new Vector3(-target.z, target.x, target.y);
            
            if (!CalculateDownIK(input)) {
                return;
            }
            for (var i = DhParas.Length - 1; i >= 0; i--) {
                DhPointMarks[i].Turn(DhParas[i].theta);
            }
            
            // 更新action和distance
            prevAction = Util.DeepClone(currAction);
            prevDistance = currDistance;
            currAction = Util.DeepClone(new []{delta.x,delta.y,delta.z});
            var disVector = TaskDestinationNode.transform.position - DhPointMarks[6].transform.position;
            currDistance = disVector.magnitude;
            steps++;
            
            //判定是否结束
            if (currDistance <= distanceStandard)
            {
                _isTerminal = true;
                _terminalType = TerminalType.Success;
                PrintEpisodeInfo();
                return;
            }
            
            if (isCollision)
            {
                _isTerminal = true;
                _terminalType = TerminalType.Collision;
                PrintEpisodeInfo();
                return;
            }

            if (steps >= stepStandard)
            {
                _isTerminal = true;
                _terminalType = TerminalType.Timeout;
                PrintEpisodeInfo();
                return;
            }
            //打印前向结果作为对比
            
            var forwardres = CalculateForwardKinematics();
            Debug.Log("RobotModule: " + $"正向运动学计算结果x:{forwardres.x} y:{forwardres.y} z:{forwardres.z}");
            forwardMark.transform.position = baseNode.transform.position + new Vector3(-forwardres.z,forwardres.y,forwardres.x);
        }
#endregion

        /// <summary>
        /// 将机械臂重置回初始位姿
        /// </summary>
        public void ResetArmToInit()
        {
            DhParas = Util.DeepClone(ConstData.AuboE5DhParas);
            for (var i = DhParas.Length - 1; i >= 0; i--) {
                DhPointMarks[i].Turn(DhParas[i].theta);
            }
            UpdateHistory($"Reset");
        }
        
        /// <summary>
        /// 将机械臂重置回训练初始位置,套用逆运动学但不计入step
        /// </summary>
        public void ResetArm()
        {
            var target = DestinationNode.transform.position - DhPointMarks[0].transform.position;
            //更改为DH坐标系的输入
            // Unity中Z的负轴为DH中的X正轴，X的正轴为Y的正轴，Y的正轴为Z的正轴
            var input = new Vector3(-target.z, target.x, target.y);
            
            if (!CalculateDownIK(input)) {
                return;
            }
            for (var i = DhParas.Length - 1; i >= 0; i--) {
                DhPointMarks[i].Turn(DhParas[i].theta);
            }
        }
        
        /// <summary>
        /// 仅根据DH参数进行正向运动学计算
        /// </summary>
        /// <returns></returns>
        public Vector3 CalculateForwardKinematics() {
            Matrix4x4 T = Matrix4x4.identity;

            // 修正后的坐标系定义（Unity Y轴为垂直方向）
            for (int i = 0; i < DhParas.Length; i++) {
                DHParas dh = DhParas[i];
        
                // 转换为弧度
                float theta = dh.theta * Mathf.Deg2Rad;
                float alpha = dh.alpha * Mathf.Deg2Rad;

                // SDH标准变换矩阵
                Matrix4x4 RotZ = Matrix4x4.Rotate(Quaternion.AngleAxis(dh.theta, Vector3.up)); // Y轴对应Z旋转
                Matrix4x4 TransZ = Matrix4x4.Translate(new Vector3(0, dh.d, 0)); // Y轴平移
                Matrix4x4 TransX = Matrix4x4.Translate(new Vector3(dh.a, 0, 0));
                Matrix4x4 RotX = Matrix4x4.Rotate(Quaternion.AngleAxis(dh.alpha, Vector3.right));

                // 正确顺序：RotZ * TransZ * TransX * RotX
                T *= (RotZ * TransZ * TransX * RotX);
            }

            // 提取基座到末端的位置
            Vector3 endPos = T.GetColumn(3);
            return endPos;
        }
        
        /// <summary>
        /// 给出目前的DH参数信息
        /// </summary>
        private string GetDHParamsLog() {
            var str = "";
            for(int i = 0;i < 6;i++) {
                str += $"\n{i} {DhParas[i]}";
            }
            return str;
        }

        private void UpdateHistory(string inner) {
            _commandQueue.Enqueue(inner);
            if (_commandQueue.Count <= 5) {
                return;
            }

            _commandQueue.Dequeue();
        }

        /// <summary>
        /// 重置所有的状态
        /// </summary>
        public void ResetAll()
        {
            //还原所有训练数值相关项
            this._isReseted = true;
            this._isTerminal = false;
            this.prevAction = new[] { 0f, 0, 0 };
            this.currAction = new[] { 0f, 0, 0 };
            this.prevDistance = 0f;
            this.currDistance = 0f;
            this.steps = 0;
            this.isCollision = false;
            
            //重置逆解目标点
            DestinationNode.transform.position = DestinationStart.transform.position;
            ResetArm();
            RegeneratePoint();
            Debug.Log($"TrainModule: 重置完毕");
        }

        /// <summary>
        /// 生成任务目标点位
        /// </summary>
        private void RegeneratePoint()
        {
            if (baseNode == null || TaskDestinationNode == null)
            {
                Debug.LogError("BaseNode 或 DestinationNode 为空");
                return;
            }

            Vector3 basePos = DestinationStart.transform.position;

            // x、y 轴 ±0.2
            float offsetX = UnityEngine.Random.Range(-0.2f, 0.2f);
            float offsetY = UnityEngine.Random.Range(-0.2f, 0.2f);

            // z 轴 ±0.3
            float offsetZ = UnityEngine.Random.Range(-0.3f, 0.3f);

            Vector3 newPos = basePos + new Vector3(offsetX, offsetZ, offsetY);

            TaskDestinationNode.transform.position = newPos;
            //
            // Debug.Log(
            //     $"重新生成目标点:\n" +
            //     $"基准点位置: {basePos}\n" +
            //     $"偏移量: ({offsetX}, {offsetY}, {offsetZ})\n" +
            //     $"目标点新位置: {newPos}"
            // );
        }

        /// <summary>
        /// 计算奖励接口
        /// </summary>
        public float ComputeReward()
        {
            var dPrev = prevDistance;
            var dCurr = currDistance;
            var aPrev = prevAction;
            var aCurr = currAction;
            
            var input = new RewardStepInput(dPrev,dCurr,aPrev,aCurr,_isTerminal,_terminalType,!_isReseted);
            var res = Util.ComputeReward(input, ConstData.DefaultRewardConfig);
            return res;
        }

        /// <summary>
        /// 打印当前回合结算内容
        /// </summary>
        public void PrintEpisodeInfo()
        {
            Debug.Log(
                "=========== 回合结算信息 ===========\n" +
                $"终止类型: {this._terminalType}\n" +
                $"使用步数: {this.steps}\n" +
                "========================================"
            );
        }
    }

    public enum AxisDirection {
        Dx,
        Dy,
        Dz
    }
}

