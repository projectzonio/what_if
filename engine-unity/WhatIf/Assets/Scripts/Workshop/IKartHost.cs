using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Bridge contract between the Workshop assembly (<c>WhatIf.Workshop.Client</c>) and the kart runtime in <c>Assembly-CSharp</c> (<c>WhatIf.Workshop.Kart</c>).
    /// Keeps <c>Assets/Scripts/Workshop/**</c> free of any compile-time reference to <c>Assembly-CSharp</c> or <c>NightRacer.*</c>.
    /// </summary>
    public interface IKartHost
    {
        bool HasKart { get; }
        bool IsDriving { get; }
        bool IsNearKart { get; }
        float DistanceAlongTrackMeters { get; }
        float KartSpeedMetersPerSec { get; }
        bool StuckTriggered { get; }
        string HudHint { get; }
        bool TryEnterKart();
        bool TryExitKart();
        bool TryGetKartBoundsCenter(out Vector3 worldCenter);
        void SetMutantEnterIgnored(bool ignored);
        void SetHeldKey(KeyCode key, bool down);
        void ReleaseAllHeldKeys();
    }
}
