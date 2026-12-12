using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The one place that decides where head-anchored readouts go.
    ///
    /// Three components used to each pick their own spot on the camera and none of them
    /// knew about the others: the anatomy loading status at (0, -0.06, 0.90), the perf
    /// HUD at (0, -0.12, 0.85) and the exit countdown at (0, -0.16, 0.90). All three
    /// live in the same scene. They sat within a couple of centimetres of each other
    /// down the middle of the view, at three different depths so they parallaxed against
    /// one another - and at 0.85-0.90 m they were exactly where the anatomy body was
    /// placed, so they rendered inside its chest.
    ///
    /// Slots here are laid out down the right periphery instead, and they are far enough
    /// apart that no readout can grow into its neighbour. One depth for all of them, and
    /// that depth sits in front of the subject rather than in it.
    ///
    /// These stay rigidly parented to the camera on purpose. Elsewhere in this project
    /// panels are damped or billboarded with a dead zone, because they are content and
    /// content that chases the head feels glued to the face. A corner HUD is the
    /// opposite case: it is chrome, it is meant to hold station in the periphery, and
    /// smoothing only lets it swing toward the middle of the view during a fast turn -
    /// which is the one thing it must never do.
    /// </summary>
    public static class HeadHud
    {
        /// <summary>Metres in front of the eye. Ahead of the subject, not level with it.</summary>
        public const float Depth = 1.10f;

        /// <summary>
        /// Metres right of centre, where right-aligned text ends.
        ///
        /// Was 0.40, which is about 20 degrees out - chosen against a workbench that sat
        /// low and central. The subject here is a 1.3 m standing figure at 1.6 m, half a
        /// metre wide, and the rows are right-aligned, so what matters is not where they
        /// end but where they reach back to. At 0.40 the frame-rate line ran back across
        /// the figure's thighs and the load summary across its hips; the first capture
        /// with a body in it has both printed over the anatomy.
        ///
        /// 0.62 m is about 29 degrees, which clears the widest part of the figure and is
        /// still inside a comfortable glance. Rows are also kept short, because a margin
        /// only fixes one end of a line.
        /// </summary>
        public const float Margin = 0.62f;

        public enum Row
        {
            /// <summary>Loading progress, then the scene summary. Up to two lines.</summary>
            Status,

            /// <summary>Frame rate and scene cost. Up to two lines.</summary>
            Perf,

            /// <summary>Hold-to-exit countdown. One line.</summary>
            Exit,

            /// <summary>
            /// Centred, larger, and deliberately in the way. Not part of the peripheral
            /// stack, and the one exception to everything this class otherwise argues.
            ///
            /// The periphery is right for chrome that must not compete with the scene.
            /// It is wrong for the single message a user must not miss: why the gesture
            /// they are performing right now is doing nothing. A dim line at the edge of
            /// vision, in a passthrough scene with a hologram in front of the user, does
            /// not get read - we know, because one was there and a user reported the
            /// build as having no way out anyway.
            ///
            /// This can only appear while a control is actively being held, so it cannot
            /// become wallpaper: stop pressing and it is gone.
            /// </summary>
            Alert,
        }

        /// <summary>Text height in metres for a row, so they stay in proportion.</summary>
        public static float SizeOf(Row row) => row switch
        {
            Row.Status => 0.028f,
            Row.Perf => 0.020f,
            Row.Alert => 0.030f,
            _ => 0.026f,
        };

        /// <summary>
        /// Local position for a row, relative to the head camera. Right-aligned text
        /// hangs leftward off this point, so the readouts share a clean right margin.
        ///
        /// The gaps allow every row its full two lines and still leave ~30 mm between
        /// blocks; a longer status message cannot push into the frame rate.
        /// </summary>
        public static Vector3 Slot(Row row)
        {
            // The alert does not follow the right-margin rule: it is centred just below
            // the eye line, where it will actually be read. Centre-align its text.
            if (row == Row.Alert) return new Vector3(0f, -0.075f, Depth);

            float y = row switch
            {
                Row.Status => -0.055f,
                Row.Perf => -0.135f,
                _ => -0.200f,
            };

            return new Vector3(Margin, y, Depth);
        }
    }
}
