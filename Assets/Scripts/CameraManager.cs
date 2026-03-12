using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace DefaultNamespace.SocketServer
{
    public class CameraManager:MonoBehaviour
    {
        public List<CameraInfo> cameras;
        
        public void Init()
        {
            cameras = new List<CameraInfo>();
        }
        
        public Task<byte[]> CaptureCameraBytesCoroutineStyle()
        {
            var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            StartCoroutine(CaptureRoutine(tcs));
            return tcs.Task;
        }

        private IEnumerator CaptureRoutine(TaskCompletionSource<byte[]> tcs)
        {
            foreach (var info in cameras)
            {
                info.sourceCamera.Render();
            }
            //todo 需要每个相机脚本的texture2d和camera，将截图移植到这里
            yield return new WaitForEndOfFrame();
            var bytes = cameras.Select(GetSingleImage).ToArray();
            var res = Util.Capture3AndPack(bytes);
            tcs.TrySetResult(res);
            
            byte[] GetSingleImage(CameraInfo info)
            {
                var previous = RenderTexture.active;
                RenderTexture.active = info.RenderImg;
                var t2d = info.temptexture;
                t2d.ReadPixels(new Rect(0, 0, ConstData.INPUT_WIDTH, ConstData.INPUT_HEIGHT), 0, 0);
                RenderTexture.active = previous;
                return t2d.EncodeToJPG();
                
            }
        }
        
    }
}