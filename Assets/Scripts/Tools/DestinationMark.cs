using UnityEngine;

namespace DefaultNamespace
{
    public class DestinationMark:MonoBehaviour
    {
        public float EdgeSize = 0.5f;
        
#if UNITY_EDITOR
        private void OnDrawGizmos() {
            Gizmos.color = Color.yellow;
            Gizmos.DrawCube(this.transform.position,new Vector3(EdgeSize,EdgeSize,EdgeSize));
        }
#endif
    }
}