using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>Counts hull collisions (the wheels are ray casts and produce none). Used by the tests to see whether the hull touched the scenery.</summary>
    public sealed class HullContactCounter : MonoBehaviour
    {
        public int EnterCount;
        public int StayCount;
        void OnCollisionEnter(Collision c) { EnterCount++; }
        void OnCollisionStay(Collision c) { StayCount++; }
    }
}
