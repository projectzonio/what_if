namespace NightRacer.Audio
{
    /// <summary>Game-thread side of one car's audio: telemetry in, <see cref="SynthParams"/> out to the audio thread via the mailbox. Allocation-free.</summary>
    public sealed class CarAudioControl
    {
        readonly SynthMailbox _mailbox;
        int _previousGear, _shiftCounter;
        readonly float _idleRpm, _redlineRpm;

        /// <summary>The parameters published by the last <see cref="Update"/> (what the smoke run logs).</summary>
        public SynthParams Last { get; private set; }
        public SynthMailbox Mailbox => _mailbox;

        public CarAudioControl(SynthMailbox mailbox) : this(mailbox, AudioMapping.IdleRpm, AudioMapping.RedlineRpm) { }

        /// <summary>Idle and redline of the car (RG-071 profile) bound the rpm the voice is told.</summary>
        public CarAudioControl(SynthMailbox mailbox, float idleRpm, float redlineRpm)
        {
            _mailbox = mailbox;
            bool ok = idleRpm > 100f && redlineRpm > idleRpm * 1.5f && redlineRpm < 30000f;
            _idleRpm = ok ? idleRpm : AudioMapping.IdleRpm;
            _redlineRpm = ok ? redlineRpm : AudioMapping.RedlineRpm;
        }

        public void Update(in AudioTelemetry t)
        {
            SynthParams p = AudioMapping.Derive(in t, ref _previousGear, ref _shiftCounter, _idleRpm, _redlineRpm);
            p.PublishTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            Last = p;
            _mailbox.Publish(in p);
        }
    }
}
