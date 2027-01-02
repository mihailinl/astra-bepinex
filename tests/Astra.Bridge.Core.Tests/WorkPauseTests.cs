// SPDX-License-Identifier: MIT
using Astra.Bridge;
using Xunit;

public class WorkPauseTests
{
    readonly WorkPause pause = new WorkPause();

    [Fact]
    public void She_puts_it_down_leaves_the_job_and_takes_it_up_again()
    {
        Assert.Equal(WorkPause.Turn.Work, pause.Step(false, 0, 0));
        Assert.Equal(WorkPause.Turn.PutDown, pause.Step(true, 0, 0));
        Assert.Equal(WorkPause.Turn.PutDown, pause.Step(true, 0, 0)); // still on its way down
        pause.Down();
        Assert.Equal(WorkPause.Turn.Aside, pause.Step(true, 0, 0));
        Assert.True(pause.Waiting);
        Assert.Equal(WorkPause.Turn.Resume, pause.Step(false, 0, 0));
        Assert.Equal(WorkPause.Turn.Work, pause.Step(false, 0, 0));
    }

    [Fact]
    public void Over_before_she_put_it_down_she_just_goes_on()
    {
        Assert.Equal(WorkPause.Turn.PutDown, pause.Step(true, 0, 0));
        Assert.Equal(WorkPause.Turn.Work, pause.Step(false, 0, 0));
    }

    [Fact]
    public void A_new_job_does_not_wait_for_the_last_ones_alarm()
    {
        pause.Step(true, 0, 0);
        pause.Down();
        pause.Reset();
        Assert.Equal(WorkPause.Turn.Work, pause.Step(false, 0, 0));
    }

    WorkPause.Turn Alarm(float now, int done = 0)
    {
        var turn = pause.Step(true, done, now);
        if (turn != WorkPause.Turn.PutDown) return turn;
        pause.Down();
        Assert.Equal(WorkPause.Turn.Resume, pause.Step(false, done, now + 5));
        return turn;
    }

    /// <summary>It sleeps by the work and you are far off: she would walk there and back for ever.</summary>
    [Fact]
    public void A_monster_that_stays_by_the_work_does_not_keep_her_off_it_for_ever()
    {
        for (int i = 0; i < WorkPause.Most; i++) Assert.Equal(WorkPause.Turn.PutDown, Alarm(i * 40));
        Assert.Equal(WorkPause.Turn.Work, Alarm(WorkPause.Most * 40));
        Assert.Equal(WorkPause.Turn.Work, Alarm(WorkPause.Most * 40 + 1));
        pause.Reset();
        Assert.Equal(WorkPause.Turn.PutDown, Alarm(200));
    }

    [Fact]
    public void With_work_done_between_or_long_after_she_heeds_every_monster()
    {
        for (int i = 0; i < 10; i++) Assert.Equal(WorkPause.Turn.PutDown, Alarm(i * 40, done: i));
        pause.Reset();
        for (int i = 0; i < 10; i++) Assert.Equal(WorkPause.Turn.PutDown, Alarm(i * (WorkPause.Running + 10)));
    }

    /// <summary>A whole meeting: she works, sees a monster, leaves the job, and has it again when it is gone.</summary>
    [Fact]
    public void A_monster_comes_and_goes_and_she_is_back_at_work()
    {
        var law = new AlarmLaw();
        var it = new[] { new AlarmSight { Id = 1, Metres = 6, Seen = true, FromYou = 8 } };
        var none = new AlarmSight[0];
        int warned = 0, worked = 0, aside = 0, resumed = 0;
        for (float t = 0; t < 30; t += 0.25f)
        {
            bool near = t >= 5 && t < 12;
            if (law.Step(near ? it : none, 0.25f)) warned++;
            switch (pause.Step(law.On, 0, t))
            {
                case WorkPause.Turn.PutDown: pause.Down(); break;
                case WorkPause.Turn.Aside: aside++; break;
                case WorkPause.Turn.Resume: resumed++; break;
                default: worked++; break;
            }
        }
        Assert.Equal(1, warned);
        Assert.Equal(1, resumed);
        Assert.InRange(aside * 0.25f, 9f, 12f); // while it is there, and 4 s after
        Assert.InRange(worked * 0.25f, 17f, 20f);
    }
}
