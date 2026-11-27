using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// Test-only chase camera for the manual laps in the InputTest scene (RG-031). The real camera is RG-032; nothing here is meant to be reused.
    /// It follows the (interpolated) transform of the car, behind and above, with a heading that lags a little so corners are visible.
    /// </summary>
    public sealed class TestFollowCamera : MonoBehaviour
    {
        public Transform Target;
        public float Distance = 9f, Height = 3.8f, HeadingFollowRate = 4f;

        float _heading;
        bool _init;

        void LateUpdate()
        {
            if (Target == null) return;
            float targetHeading = Target.eulerAngles.y;
            if (!_init) { _heading = targetHeading; _init = true; }
            _heading = Mathf.LerpAngle(_heading, targetHeading, 1f - Mathf.Exp(-HeadingFollowRate * Time.deltaTime));
            Quaternion yaw = Quaternion.Euler(0f, _heading, 0f);
            Vector3 pos = Target.position - yaw * Vector3.forward * Distance + Vector3.up * Height;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(Target.position + Vector3.up * 0.8f - pos, Vector3.up));
        }
    }
}
