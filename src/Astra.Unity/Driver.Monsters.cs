// SPDX-License-Identifier: MIT
// A shard of the driver: the monsters near her (GameIntegration.UseMonsters), by the rule of AlarmLaw.
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace Astra.Unity
{
    public sealed partial class Driver
    {
        /// <summary>She looks round for monsters this often, seconds.</summary>
        const float LookEvery = 0.25f;
        /// <summary>The words stay this long, seconds.</summary>
        const float WordsFor = 3.5f;
        /// <summary>Something met this near a monster's middle is no wall before it, metres: less than a thin wall
        /// and half a small monster, or she would see one that walks along the other side.</summary>
        const float OnIt = 0.15f;

        readonly AlarmLaw alarm = new AlarmLaw();
        readonly List<Monster> monsters = new List<Monster>();
        readonly List<AlarmSight> sights = new List<AlarmSight>();
        readonly Dictionary<int, Vector3> monsterAt = new Dictionary<int, Vector3>();
        float sinceLook;
        string lastWords;
        SpeechBubble bubble;
        readonly Feature listing = new Feature("the game's list of monsters");
        readonly Feature speaking = new Feature("her warning of monsters");
        readonly Feature gameWords = new Feature("the game's own way to show her words");

        internal static void Warn(string m) => log?.LogWarning(m);

        /// <summary>One frame, before her brain's: what alarms her now (<see cref="FrameContext.Alarm"/>).</summary>
        void StepMonsters()
        {
            frame.Alarm = null;
            var source = integration?.MonsterSource;
            if (source == null || listing.Off || flat || !her.Placed || !(frame.Player is PlayerInfo you))
            {
                alarm.Reset();
                integration?.InSight.Clear();
                sinceLook = 0;
                return;
            }
            if (bubble != null) bubble.Place(her.Position + Vector3.up * frame.HerHeight * 1.12f, frame.Camera);
            sinceLook += frame.DeltaTime;
            if (sinceLook >= LookEvery)
            {
                float passed = sinceLook;
                sinceLook = 0;
                monsters.Clear();
                // Its own fault, and only this goes off with it: her brain and the work in her hands go on.
                if (!listing.Run(source, monsters, warn)) monsters.Clear();
                See(you.Feet);
                if (alarm.Step(sights, passed)) SayIt(you);
            }
            if (!alarm.On || !monsterAt.TryGetValue(alarm.Id, out var at)) return;
            frame.Alarm = new MonsterAlarm
            {
                At = at,
                InTheWay = AlarmLaw.InTheWay(her.Position.x, her.Position.z, you.Feet.x, you.Feet.z, at.x, at.z),
            };
        }

        // Apart from StepMonsters: what its lambda holds is made only when she speaks.
        void SayIt(PlayerInfo you) => speaking.Run(() => WarnOf(monsterAt[alarm.Id], you), warn);

        /// <summary>How far each is from her, and whether anything stands between it and her eyes.</summary>
        void See(Vector3 yours)
        {
            sights.Clear();
            integration.InSight.Clear();
            if (monsterAt.Count > 256) monsterAt.Clear();
            var eyes = her.Position + Vector3.up * frame.HerHeight * 0.9f;
            for (int i = 0; i < monsters.Count; i++)
            {
                var m = monsters[i];
                if (m.Body == null || !Finite(m.Centre)) continue;
                var to = m.Centre - eyes;
                float metres = to.magnitude;
                if (metres > AlarmLaw.Gone) continue;
                int id = m.Body.GetInstanceID();
                bool seen = metres < OnIt || !frame.Raycast(eyes, to / metres, metres, out var hit)
                    || metres - hit.distance < OnIt || hit.collider != null && hit.collider.transform.IsChildOf(m.Body.transform);
                if (seen)
                {
                    monsterAt[id] = m.Centre;
                    integration.InSight.Add(m);
                }
                sights.Add(new AlarmSight { Id = id, Metres = metres, Seen = seen, FromYou = Vector3.Distance(m.Centre, yours) });
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void WarnOf(Vector3 at, PlayerInfo you)
        {
            var look = frame.Camera.transform.forward;
            var to = at - you.Feet;
            string words = AlarmLines.Say(AlarmLines.Of(look.x, look.z, to.x, to.z), Application.systemLanguage == SystemLanguage.Russian, lastWords);
            lastWords = words;
            log.LogInfo($"monster: she warns of one {Vector3.Distance(at, her.Position):0.0} m from her, {Vector3.Distance(at, you.Feet):0.0} m from the player");
            var own = integration?.MonsterWords;
            bool shown = false;
            if (own != null && gameWords.Run(() => shown = own(words), warn) && shown) return;
            if (bubble == null)
            {
                bubble = gameObject.AddComponent<SpeechBubble>();
                bubble.Place(her.Position + Vector3.up * frame.HerHeight * 1.12f, frame.Camera);
            }
            bubble.Show(words, WordsFor);
        }
    }
}
