using System.Collections;
using DefaultNamespace;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

/// <summary>
/// 每 5 帧将指定 Camera 的画面更新到当前物体上的 RawImage
/// </summary>
[RequireComponent(typeof(RawImage))]
public class CameraInfo : MonoBehaviour
{
    [Header("Source Camera")]
    public Camera sourceCamera;
    public Texture2D temptexture;

    private RawImage _rawImage;
    public RenderTexture RenderImg;
    private int _frameCounter;
    
    
    private void Awake()
    {
        _rawImage = GetComponent<RawImage>();

        if (sourceCamera == null)
        {
            Debug.LogError("Source Camera is not assigned.");
            enabled = false;
            return;
        }

        // RenderImg = sourceCamera;

        sourceCamera.targetTexture = RenderImg;
        _rawImage.texture = RenderImg;
        
        temptexture = new Texture2D(ConstData.INPUT_WIDTH, ConstData.INPUT_HEIGHT, TextureFormat.ARGB32, false);
    }

    private void Update()
    {
        _frameCounter++;

        if (_frameCounter % 5 != 0)
            return;

        // 强制相机渲染到 RenderTexture
        sourceCamera.Render();

        // RawImage 的 texture 已绑定 renderTexture，这里无需再次赋值
        // 若后续需要切换 RenderTexture，可在此处处理
    }

    private void OnDestroy()
    {
        if (sourceCamera != null && sourceCamera.targetTexture == RenderImg)
        {
            sourceCamera.targetTexture = null;
        }
    }
}