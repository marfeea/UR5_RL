using System;
using UnityEngine;
namespace DefaultNamespace
{
    public class ColliderEntity:MonoBehaviour
    {
        public MoveController controller;

        private void OnTriggerEnter(Collider other)
        {
            controller.isCollision = true;
            Debug.Log($"TestModule: 碰撞对象为：{other.gameObject.name} 碰撞体为：{gameObject.name}");
        }
    }
}