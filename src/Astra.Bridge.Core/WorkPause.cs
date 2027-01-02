// SPDX-License-Identifier: MIT
namespace Astra.Bridge
{
    /// <summary>
    /// One job of hers across an alarm (a monster near her: the SDK's <c>FrameContext.Alarm</c>), for a brain with
    /// work of its own. Alarmed, she first puts down what she holds, then leaves the job be, and takes it up where she
    /// left it once the alarm is over; the job is never lost to it. Ask <see cref="Step"/> once a frame.
    /// </summary>
    public sealed class WorkPause
    {
        /// <summary>What becomes of the job this frame.</summary>
        public enum Turn
        {
            /// <summary>It goes on.</summary>
            Work,
            /// <summary>It brings what she holds down; once it has, say so (<see cref="Down"/>).</summary>
            PutDown,
            /// <summary>It waits, and the frame is not its own.</summary>
            Aside,
            /// <summary>It goes on again, this frame: what she was at may have moved since.</summary>
            Resume,
        }

        /// <summary>The job waits for the alarm to be over.</summary>
        public bool Waiting { get; private set; }

        /// <summary>One frame with a job in hand.</summary>
        public Turn Step(bool alarmed)
        {
            if (alarmed) return Waiting ? Turn.Aside : Turn.PutDown;
            if (!Waiting) return Turn.Work;
            Waiting = false;
            return Turn.Resume;
        }

        /// <summary>Her hands are empty: the job waits from now on.</summary>
        public void Down() => Waiting = true;

        /// <summary>The job ended, or another began.</summary>
        public void Reset() => Waiting = false;
    }
}
