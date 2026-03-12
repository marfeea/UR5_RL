using System;
using Unity.VisualScripting;
using UnityEngine;

namespace DefaultNamespace {
    public struct DHParas {
        public float a;
        public float d;
        public float alpha;
        public float theta;
        public DHParas(float a, float d, float alpha, float theta) {
            this.a = a;
            this.d = d;
            this.alpha = alpha;
            this.theta = theta;
        }

        public override string ToString() {
            return $"a:{a} d:{d} alpha:{alpha} theta:{theta}";
        }
    }

   
    public enum TurnDirection {
        Dx,
        Dy,
        Dz
    }
    
    
    public class DHPointMark: MonoBehaviour {
        public float EdgeSize = 0.1f;
        public int IsClockwise = 1;
        public float AngleOffset = 0f;
        public TurnDirection direction = TurnDirection.Dx;

        public void Turn(float turnAngle)
        {
            float a = (turnAngle + AngleOffset) * IsClockwise;

            switch (direction)
            {
                case TurnDirection.Dx:
                    transform.localRotation = Quaternion.Euler(a, 0f, 0f);
                    break;
                case TurnDirection.Dy:
                    transform.localRotation = Quaternion.Euler(0f, a, 0f);
                    break;
                case TurnDirection.Dz:
                    transform.localRotation = Quaternion.Euler(0f, 0f, a);
                    break;
            }
        }
        
#if UNITY_EDITOR
        private void OnDrawGizmos() {
            Gizmos.color = Color.cyan;
            Gizmos.DrawCube(this.transform.position,new Vector3(EdgeSize,EdgeSize,EdgeSize));
        }
#endif
    }
}