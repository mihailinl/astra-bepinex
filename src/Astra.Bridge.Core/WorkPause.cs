// SPDX-License-Identifier: MIT
namespace Astra.Bridge
{
    /// <summary>
    /// One job of hers across an alarm (a monster near her: the SDK's <c>FrameContext.Alarm</c>), for a brain with
    /// work of its own. Alarmed, she first puts down what she holds, then leaves the job be, and takes it up where she
    /// left it once the alarm is over; the job is never lost to it. A monster that stays by the work would call her
    /// off it each time she comes back: after <see cref="Most"/> times with nothing done between she works on past it.
    /// Ask <see cref="Step"/> once a frame.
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

        /// <summary>A job waits for alarms this many times running, with nothing done between...</summary>
        public const int Most = 3;
        /// <summary>...each begun no later than this after she went back to it, seconds.</summary>
        public const float Running = 120f;

        int times, doneThen;
        float resumedAt;

        /// <summary>The job waits for the alarm to be over.</summary>
        public bool Waiting { get; private set; }

        /// <summary>One frame with a job in hand.</summary>
        /// <param name="done">How much of the job is done: anything that grows as it goes on.</param>
        /// <param name="now">The time, seconds.</param>
        public Turn Step(bool alarmed, int done, float now)
        {
            if (Waiting)
            {
                if (alarmed) return Turn.Aside;
                Waiting = false;
                resumedAt = now;
                return Turn.Resume;
            }
            if (!alarmed) return Turn.Work;
            if (times > 0 && (done != doneThen || now - resumedAt > Running)) times = 0;
            doneThen = done;
            return times >= Most ? Turn.Work : Turn.PutDown;
        }

        /// <summary>Her hands are empty: the job waits from now on.</summary>
        public void Down()
        {
            if (!Waiting) times++;
            Waiting = true;
        }

        /// <summary>The job ended, or another began.</summary>
        public void Reset()
        {
            Waiting = false;
            times = 0;
        }
    }
}
