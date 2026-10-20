using System.Threading;

namespace NightRacer.Audio
{
    /// <summary>
    /// Single-writer / single-reader lock-free snapshot hand-over (seqlock). The game thread publishes, the audio thread reads; neither blocks and neither
    /// allocates. If the reader catches a write in progress it keeps its previous copy, which is what a smoothing synth wants anyway.
    /// </summary>
    public sealed class SynthMailbox
    {
        int _version;
        SynthParams _data;

        public void Publish(in SynthParams p)
        {
            Interlocked.Increment(ref _version);   // odd = write in progress (full fence)
            _data = p;
            Interlocked.Increment(ref _version);  // even = stable
        }

        /// <summary>Copies the latest stable snapshot into <paramref name="p"/>; false (p untouched) when a write was in progress on every try.</summary>
        public bool TryRead(ref SynthParams p)
        {
            for (int i = 0; i < 4; i++)
            {
                int v1 = Volatile.Read(ref _version);
                if ((v1 & 1) != 0) continue;
                SynthParams copy = _data;
                Thread.MemoryBarrier();
                if (Volatile.Read(ref _version) == v1) { p = copy; return true; }
            }
            return false;
        }
    }
}
