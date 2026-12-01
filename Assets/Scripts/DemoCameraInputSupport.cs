using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.EnhancedTouch;
#endif

/// <summary>CesiumCameraControllerが使用するEnhancedTouchを明示的に初期化します。</summary>
[DefaultExecutionOrder(-1000)]
[DisallowMultipleComponent]
public class DemoCameraInputSupport : MonoBehaviour
{
    private void OnEnable()
    {
#if ENABLE_INPUT_SYSTEM
        // Enable/Disableは参照カウント式。他の入力システムの利用を妨げません。
        EnhancedTouchSupport.Enable();
#endif
    }

    private void OnDisable()
    {
#if ENABLE_INPUT_SYSTEM
        EnhancedTouchSupport.Disable();
#endif
    }
}
