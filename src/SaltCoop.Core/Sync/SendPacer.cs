namespace SaltCoop.Core.Sync
{
    /// <summary>
    /// Holds a send rate on a fixed schedule. Scheduling from "now" instead loses time on every frame, because game updates
    /// arrive late and in bunches. After a long stall the schedule restarts rather than sending the backlog.
    /// </summary>
    public sealed class SendPacer
    {
        private const double MaxBehindSeconds = 0.25;

        private readonly double _interval;
        private double _next = double.NegativeInfinity;

        public SendPacer(double perSecond) { _interval = 1.0 / perSecond; }

        public bool IsDue(double now)
        {
            if (now < _next) return false;
            _next = now - _next > MaxBehindSeconds ? now + _interval : _next + _interval;
            return true;
        }
    }
}
