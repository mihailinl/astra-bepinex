// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Astra.Sdk
{
    /// <summary>A monster of the game, as <see cref="GameIntegration.UseMonsters"/> lists it.</summary>
    public struct Monster
    {
        /// <summary>The component it is known by: its own colliders, at or under this object, never hide it.</summary>
        public Component Body;
        /// <summary>The middle of its body, in the world: what she must see of it.</summary>
        public Vector3 Centre;

        public Monster(Component body, Vector3 centre)
        {
            Body = body;
            Centre = centre;
        }
    }

    /// <summary>The monster that alarms her now (<see cref="FrameContext.Alarm"/>).</summary>
    public struct MonsterAlarm
    {
        /// <summary>The middle of its body, where she last saw it.</summary>
        public Vector3 At;
        /// <summary>It stands between her and the player: going to them leads her to it, so she waits where she is.</summary>
        public bool InTheWay;
    }

    public sealed partial class GameIntegration
    {
        internal Action<List<Monster>> MonsterSource;
        internal Func<string, bool> MonsterWords;
        internal readonly List<Monster> InSight = new List<Monster>();

        /// <summary>The monsters she sees now (her last look, at most a quarter of a second old): within 13 m of
        /// her, nothing solid between. What her AI may be told of: never one behind a wall. Empty while she is not
        /// drawn.</summary>
        public IReadOnlyList<Monster> MonstersInSight => InSight;

        /// <summary>
        /// The monsters of this game: <paramref name="list"/> adds each one that is alive and would hurt the player
        /// (leave out the harmless ones). It is asked four times a second while she is drawn and there is a player.
        /// The rule is the foundation's, the same in every game: she notices one within 10 m of her that nothing
        /// hides from her, warns the player in a few ready words over her head (no AI, nothing spent), once per
        /// monster and with a pause between warnings, and is alarmed until it is gone. What she does meanwhile is
        /// your brain's: <see cref="FrameContext.Alarm"/>.
        /// </summary>
        /// <param name="list">Adds the monsters to the list it is given (empty at each call).</param>
        /// <param name="say">Optional: shows the words by the game's own means; false when it could not, and then
        /// the foundation's bubble shows them.</param>
        public GameIntegration UseMonsters(Action<List<Monster>> list, Func<string, bool> say = null)
        {
            MonsterSource = list;
            MonsterWords = say;
            return this;
        }
    }
}
