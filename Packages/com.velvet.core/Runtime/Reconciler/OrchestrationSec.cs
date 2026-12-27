using System;

namespace Velvet
{
    // Seconds of child orchestration, part of which a render under way may not be able to measure yet
    // (MotionOrchestrationWait.HeldSec). Read as a number only where a play starts.
    internal readonly struct OrchestrationSec
    {
        private readonly double _known;
        private readonly Func<double>? _late;

        private OrchestrationSec(double known, Func<double>? late) => (_known, _late) = (known, late);

        public static OrchestrationSec Of(double known) => new(known, null);

        public static OrchestrationSec Late(Func<double> read) => new(0.0, read);

        public bool IsKnown => _late == null;

        public bool IsZero => _late == null && _known == 0.0;

        public double Read() => _late == null ? _known : _late();

        public static implicit operator float(OrchestrationSec seconds) => (float)seconds.Read();

        public static OrchestrationSec operator +(OrchestrationSec a, OrchestrationSec b)
            => a.IsKnown && b.IsKnown ? Of(a._known + b._known) : LateSum(a, b);

        public static OrchestrationSec Later(OrchestrationSec a, OrchestrationSec b)
            => a.IsKnown && b.IsKnown ? Of(Math.Max(a._known, b._known)) : LateMax(a, b);

        private static OrchestrationSec LateSum(OrchestrationSec a, OrchestrationSec b) => Late(() => a.Read() + b.Read());

        private static OrchestrationSec LateMax(OrchestrationSec a, OrchestrationSec b)
            => Late(() => Math.Max(a.Read(), b.Read()));
    }
}
