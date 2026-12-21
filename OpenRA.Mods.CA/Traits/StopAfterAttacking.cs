#region Copyright & License Information
/**
 * Copyright (c) The OpenRA Combined Arms Developers (see CREDITS).
 * This file is part of OpenRA Combined Arms, which is free software.
 * It is made available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License,
 * or (at your option) any later version. For more information, see COPYING.
 */
#endregion

using System.Collections.Generic;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.CA.Traits
{
	[Desc("Issues a stop order after attacking a specified number of times.")]
	public class StopAfterAttackingInfo : PausableConditionalTraitInfo
	{
		[Desc("Name of the armaments that trigger the stop after attacking behavior.")]
		public readonly HashSet<string> ArmamentNames = new HashSet<string>() { "primary" };

		[Desc("Shots required before issuing stop order.")]
		public readonly int RequiredShots = 1;

		[Desc("Should the stop after attacking behavior be cyclic?")]
		public readonly bool IsCyclic = true;

		[Desc("Valid target types for the stop after attacking behavior.")]
		public readonly BitSet<TargetableType> ValidTargets = new BitSet<TargetableType>("Ground", "Water");

		public override object Create(ActorInitializer init) { return new StopAfterAttacking(init, this); }
	}

	public class StopAfterAttacking : PausableConditionalTrait<StopAfterAttackingInfo>, INotifyAttack
	{
		int shotsFired = 0;

		public StopAfterAttacking(ActorInitializer init, StopAfterAttackingInfo info)
			: base(info) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled || IsTraitPaused)
				return;

			if (!Info.ArmamentNames.Contains(a.Info.Name))
				return;

			var targetTypes = target.Actor?.GetEnabledTargetTypes() ?? new BitSet<TargetableType>();

			if (!Info.ValidTargets.IsEmpty && !Info.ValidTargets.Overlaps(targetTypes))
				return;

			shotsFired++;

			if (shotsFired == Info.RequiredShots)
			{
				self.World.IssueOrder(new Order("Stop", self, false));

				if (Info.IsCyclic)
					shotsFired = 0;
			}
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }
	}
}
