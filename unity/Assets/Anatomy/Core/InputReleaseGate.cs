using UnityEngine;

namespace Anatomy
{
    /// <summary>Require neutral input after focus, tracking, or input-source changes.</summary>
    public sealed class InputReleaseGate
    {
        HandSource m_LeftSource, m_RightSource;
        bool m_LeftTracked, m_RightTracked;
        public bool Armed { get; private set; }

        public void Reset() => Armed = false;

        public bool Sample(XrHands.HandState left, XrHands.HandState right, bool focus)
        {
            if (!focus || left.Source != m_LeftSource || right.Source != m_RightSource ||
                left.Tracked != m_LeftTracked || right.Tracked != m_RightTracked)
                Armed = false;

            m_LeftSource = left.Source;
            m_RightSource = right.Source;
            m_LeftTracked = left.Tracked;
            m_RightTracked = right.Tracked;

            if (focus && !Armed && Neutral(left) && Neutral(right)) Armed = true;
            return Armed && focus;
        }

        static bool Neutral(XrHands.HandState hand) => !hand.Tracked ||
            (hand.Trigger <= 0.4f && hand.Grip <= 0.4f && !hand.Primary && !hand.Secondary &&
             Mathf.Abs(hand.Stick.x) <= 0.18f && Mathf.Abs(hand.Stick.y) <= 0.18f);
    }
}
