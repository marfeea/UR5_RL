using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Serialization;

namespace DefaultNamespace.SocketServer
{
    public class ProgramStart:MonoBehaviour
    {
        public int desPort = 9000;
        public Transform dynamicNode;
        public Transform staticNode;
        public Transform canvasNode;
        public Transform mgrNode;
        // private Server _socketServer;
        private MsgServer _msgServer;
        private CameraManager _cameraMgr;
        public MoveController moveCon;
        
        
        private void Start()
        {
            _msgServer = new MsgServer(desPort);
            _msgServer.Init();
            _cameraMgr = mgrNode.GetComponent<CameraManager>();
            _cameraMgr.cameras = GetCurrentCamera();
            _msgServer.CameraMgr = _cameraMgr;
            _msgServer.MoveCon = moveCon;
            
            Debug.Log("NetworkModule:"+ "开始监听");
            // StartCoroutine(TestFunc());
        }

        private void Update()
        {
            _msgServer.OnUpdate();
        }

        private void OnDestroy()
        {
            _msgServer.Stop();
        }

        private List<CameraInfo> GetCurrentCamera()
        {
            return canvasNode.GetComponentsInChildren<CameraInfo>().ToList();
        }

        public IEnumerator TestFunc()
        {
            yield return new WaitForSeconds(1f);
            var moveController = dynamicNode.GetComponentInChildren<MoveController>();
            // moveController.DhPointMarks[6].transform.position -= new Vector3(0,4 * 0.05f,0);
            // moveController.DhPointMarks[6].transform.position -= new Vector3(1 * 0.05f,0,0);
            // moveController.ApplicateIK();
        }
    }
}