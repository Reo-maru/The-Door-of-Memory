using UnityEngine;
using UnityEngine.UI;

public class WebCamToRawImage : MonoBehaviour
{
    public RawImage targetImage;
    public AspectRatioFitter aspectFitter;

    private WebCamTexture webcamTexture;

    void Start()
    {
        WebCamDevice[] devices = WebCamTexture.devices;

        if (devices.Length == 0)
        {
            Debug.LogError("カメラが見つかりません");
            return;
        }

        string cameraName = devices[0].name;

        webcamTexture = new WebCamTexture(cameraName, 1280, 720, 30);
        webcamTexture.Play();

        targetImage.texture = webcamTexture;
    }

    void Update()
    {
        if (webcamTexture == null) return;
        if (webcamTexture.width <= 16) return;

        float ratio = (float)webcamTexture.width / webcamTexture.height;

        if (aspectFitter != null)
        {
            aspectFitter.aspectRatio = ratio;
        }

        targetImage.rectTransform.localEulerAngles =
            new Vector3(0, 0, -webcamTexture.videoRotationAngle);

        targetImage.uvRect = webcamTexture.videoVerticallyMirrored
            ? new Rect(0, 1, 1, -1)
            : new Rect(0, 0, 1, 1);
    }

    void OnDestroy()
    {
        if (webcamTexture != null)
        {
            webcamTexture.Stop();
        }
    }
}