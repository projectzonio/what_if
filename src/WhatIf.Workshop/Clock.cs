using System;

namespace WhatIf.Workshop
{
    public interface IClock
    {
        DateTime UtcNow { get; }
        string Source { get; }
    }

    /// <summary>
    /// Host PC wall-clock in UTC (Source = "pc").
    /// </summary>
    public sealed class SystemClock : IClock
    {
        public const string PcSource = "pc";

        public DateTime UtcNow
        {
            get { return DateTime.UtcNow; }
        }

        public string Source
        {
            get { return PcSource; }
        }
    }
}
