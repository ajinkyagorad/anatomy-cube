using System;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        CellularFilm m_ScaleFilm;
        int m_ScaleSegment = -1;
        double m_ScaleStart, m_ScaleArrival, m_ScalePathArrival, m_ScaleEnd;

        // Advance the clock of the existing guided path only. Both keys, the camera angle
        // and the narration clock stay authored. Re-seeking gives the same view.
        void CellAdvanceNarratedScale(int segment, double time, ref CellV3 target, ref double distance, ref CellV3 direction)
        {
            if (m_ScaleFilm != m_Cell || m_ScaleSegment != segment)
            {
                m_ScaleFilm = m_Cell;
                m_ScaleSegment = segment;
                PlanNarratedScale(segment);
            }
            if (time <= m_ScaleStart || time >= m_ScaleEnd || m_ScaleArrival <= m_ScaleStart) return;
            // Two monotone cubic intervals. Matching the slopes at the join and at the
            // untouched start avoids a step when a cue is entered or the slider is dragged.
            double tailSlope = (m_ScaleEnd - m_ScalePathArrival) / (m_ScaleEnd - m_ScaleArrival);
            double pathTime = time <= m_ScaleArrival
                ? ScaleClock(time, m_ScaleStart, m_ScaleArrival, m_ScaleStart, m_ScalePathArrival, 1, tailSlope)
                : ScaleClock(time, m_ScaleArrival, m_ScaleEnd, m_ScalePathArrival, m_ScaleEnd, tailSlope, tailSlope);
            CellBaseAt(segment, pathTime, true, out target, out distance, out direction);
        }

        static double ScaleClock(double t, double a, double b, double x, double y, double leftSlope, double rightSlope)
        {
            double u = (t - a) / (b - a);
            return x + (y - x) * CellEase(u) + (b - a) * u * (1 - u) * ((1 - u) * leftSlope - u * rightSlope);
        }

        static int NarratedScaleLevel(CellularFilm.Cue cue)
        {
            if (cue.ScreenOnly || cue.GlowDraws == null || cue.GlowDraws.Length == 0) return -1;
            int fade = cue.GlowDraws[0].Fade;
            foreach (var draw in cue.GlowDraws) if (draw.Fade != fade) return -1;
            return fade;
        }

        void PlanNarratedScale(int i)
        {
            m_ScaleArrival = m_ScaleEnd = m_ScaleStart = 0;
            var film = m_Cell;
            if (i == 0 || film.CueFrom.Length <= i) return;
            var seg = film.Segs[i];
            double start = seg.Start, end = start + seg.Dur;
            var from = CellKeyOf(i - 1, true);
            var to = CellKeyOf(i, true);
            film.ResolveCues();
            for (int k = film.CueFrom[i]; k < film.CueTo[i]; k++)
            {
                var cue = film.Cues[k];
                int level = NarratedScaleLevel(cue);
                if (cue.VisFrom <= cue.T || level < 0 || cue.T <= start || cue.T >= end)
                {
                    // Preserve earlier speech at its authored scale.
                    start = Math.Max(start, cue.Until);
                    continue;
                }
                var fade = film.Levels[level];
                if (CellularFilm.AlphaOf(fade, from.D) >= .5f || CellularFilm.AlphaOf(fade, to.D) < .65f) return;
                // Keep explicit camera moves and other named levels at their original times.
                for (int n = k; n < film.CueTo[i]; n++)
                {
                    var later = film.Cues[n];
                    int laterLevel = NarratedScaleLevel(later);
                    if (later.CamMode != 0 || (laterLevel >= 0 && laterLevel != level)) return;
                }
                CellBaseAt(i, cue.T, true, out _, out double wordDistance, out _);
                if (CellularFilm.AlphaOf(fade, wordDistance) >= .6f) return;
                double low = cue.T, high = end;
                for (int n = 0; n < 16; n++)
                {
                    double mid = (low + high) * .5;
                    CellBaseAt(i, mid, true, out _, out double d, out _);
                    if (CellularFilm.AlphaOf(fade, d) < .6f) low = mid; else high = mid;
                }
                // A short spoken lead cannot consume an arbitrarily long anatomical zoom.
                double arrival = Math.Max(cue.T, start + Math.Max(CellularFilm.CueEaseS, (high - start) / 4));
                if (arrival >= high || arrival >= cue.Until || high >= end) return;
                m_ScaleStart = start; m_ScaleEnd = end;
                m_ScaleArrival = arrival; m_ScalePathArrival = high;
                return;
            }
        }
    }
}
