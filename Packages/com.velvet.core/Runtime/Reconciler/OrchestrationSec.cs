using System;

namespace Velvet
{
    // When a play of child orchestration starts, in seconds from render-commit time: the BeforeChildren and AfterChildren
    // waits that hold it back, which Framer sequences ahead of a play, and the slot behind them (delayChildren and the
    // stagger), which it hands the play as its delay. Held apart, since the slot cannot be told from the sum of the two
    // where a wait never ends.
    internal readonly record struct OrchestrationStart(OrchestrationSec WaitSec, OrchestrationSec SlotSec = default)
    {
        public OrchestrationSec Sec => WaitSec + SlotSec;

        public bool IsKnown => WaitSec.IsKnown && SlotSec.IsKnown;

        public bool IsZero => WaitSec.IsZero && SlotSec.IsZero;

        // Held back until endSec where that is later.
        public OrchestrationStart NotBefore(OrchestrationSec endSec)
            => this with { WaitSec = OrchestrationSec.Later(WaitSec, endSec - SlotSec) };

        public static implicit operator float(OrchestrationStart start) => start.Sec;
    }

    // Seconds of child orchestration, part of which a render under way may not be able to measure yet
    // (MotionOrchestrationWait.HeldSec) or count yet (MotionOrchestrationFrame.SlotCountedBack). Converted to
    // a number they are an estimate, since measuring lays the panel out: Read does, once the pass's ops have run.
    internal readonly struct OrchestrationSec
    {
        private readonly double _known;
        // Given whether to measure.
        private readonly Func<bool, double>? _late;

        private OrchestrationSec(double known, Func<bool, double>? late) => (_known, _late) = (known, late);

        public static OrchestrationSec Of(double known) => new(known, null);

        public static OrchestrationSec Late(Func<bool, double> read) => new(0.0, read);

        public bool IsKnown => _late == null;

        public bool IsZero => _late == null && _known == 0.0;

        public double Read(bool measures = true) => _late == null ? _known : _late(measures);

        public static implicit operator float(OrchestrationSec seconds) => (float)seconds.Read(measures: false);

        public static OrchestrationSec operator +(OrchestrationSec a, OrchestrationSec b)
            => a.IsKnown && b.IsKnown ? Of(a._known + b._known) : LateSum(a, b);

        public static OrchestrationSec operator -(OrchestrationSec a, OrchestrationSec b)
            => a.IsKnown && b.IsKnown ? Of(a._known - b._known) : LateDifference(a, b);

        public static OrchestrationSec Later(OrchestrationSec a, OrchestrationSec b)
            => a.IsKnown && b.IsKnown ? Of(Math.Max(a._known, b._known)) : LateMax(a, b);

        private static OrchestrationSec LateSum(OrchestrationSec a, OrchestrationSec b) => Late(measures => a.Read(measures) + b.Read(measures));

        private static OrchestrationSec LateDifference(OrchestrationSec a, OrchestrationSec b)
            => Late(measures => a.Read(measures) - b.Read(measures));

        private static OrchestrationSec LateMax(OrchestrationSec a, OrchestrationSec b)
            => Late(measures => Math.Max(a.Read(measures), b.Read(measures)));
    }
}
