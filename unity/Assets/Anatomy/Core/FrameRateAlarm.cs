namespace Anatomy
{
    /// <summary>One quiet alarm for sustained application frame rates below 60 FPS.</summary>
    public sealed class FrameRateAlarm
    {
        float elapsed, lowDuration, cooldown;
        int frames;
        public void Reset() { elapsed=lowDuration=cooldown=0; frames=0; }
        public bool Sample(float dt, bool eligible)
        {
            if (!eligible) { Reset(); return false; }
            if (dt<=0 || float.IsNaN(dt) || float.IsInfinity(dt)) return false;
            cooldown=System.Math.Max(0,cooldown-dt);
            elapsed+=dt; frames++;
            if (elapsed<.5f) return false;
            float fps=frames/elapsed;
            // Avoid a false alarm from float rounding at exactly 60 FPS.
            lowDuration=fps<59.999f ? lowDuration+elapsed : 0;
            elapsed=0; frames=0;
            if (lowDuration<1f || cooldown>0) return false;
            cooldown=3f; lowDuration=0; return true;
        }
    }
}
