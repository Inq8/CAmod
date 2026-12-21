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
using System.Linq;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.CA.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Manages AI infiltration logic.")]
	public class InfiltrationManagerBotModuleInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Actor types to manage using their Infiltrates trait.")]
		public readonly HashSet<string> InfiltratingActorTypes = new();

		[ActorReference(dictionaryReference: LintDictionaryReference.Keys)]
		[Desc("Optional target types for each infiltrating actor type, in addition to its Infiltrates requirements.",
			"Actors not listed have no additional target type restrictions.")]
		public readonly Dictionary<string, BitSet<TargetableType>> InfiltratorTargetTypes = new();

		[Desc("Minimum delay in ticks between assigning infiltration orders.")]
		public readonly int MinimumInfiltrationDelay = 500;

		[Desc("Only consider infiltration and disguise targets visible to the bot.")]
		public readonly bool CheckTargetsForVisibility = true;

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			if (MinimumInfiltrationDelay <= 0)
				throw new YamlException("InfiltrationManagerBotModule.MinimumInfiltrationDelay must be greater than zero.");
		}

		public override object Create(ActorInitializer init) { return new InfiltrationManagerBotModule(init.Self, this); }
	}

	public class InfiltrationManagerBotModule : ConditionalTrait<InfiltrationManagerBotModuleInfo>, IBotTick, INotifyActorDisposing
	{
		readonly World world;
		readonly Player player;
		readonly ActorIndex.OwnerAndNamesAndTrait<InfiltratesInfo> infiltratingActors;
		readonly HashSet<Actor> activeInfiltrators = new();
		int infiltrationDelayTicks;

		public InfiltrationManagerBotModule(Actor self, InfiltrationManagerBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;

			if (world.Type != WorldType.Editor)
				infiltratingActors = new ActorIndex.OwnerAndNamesAndTrait<InfiltratesInfo>(world, info.InfiltratingActorTypes, player);
		}

		protected override void TraitEnabled(Actor self)
		{
			infiltrationDelayTicks = world.LocalRandom.Next(Info.MinimumInfiltrationDelay);
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (--infiltrationDelayTicks > 0)
				return;

			infiltrationDelayTicks = Info.MinimumInfiltrationDelay;
			QueueInfiltrationOrders(bot);
		}

		void QueueInfiltrationOrders(IBot bot)
		{
			if (Info.InfiltratingActorTypes.Count == 0 || player.WinState != WinState.Undefined)
				return;

			activeInfiltrators.RemoveWhere(a => a.Owner != player || a.IsDead || !a.IsInWorld || a.IsIdle);

			foreach (var infiltrator in infiltratingActors.Actors)
			{
				if (infiltrator.IsDead || !infiltrator.IsInWorld || !infiltrator.IsIdle ||
					!infiltrator.Info.HasTraitInfo<IPositionableInfo>() || activeInfiltrators.Contains(infiltrator))
					continue;

				var infiltrates = infiltrator.TraitsImplementing<Infiltrates>().Where(t => !t.IsTraitDisabled).ToArray();
				if (infiltrates.Length == 0)
					continue;

				var hasTargetTypes = Info.InfiltratorTargetTypes.TryGetValue(infiltrator.Info.Name, out var targetTypes);
				var target = world.Actors
					.Where(a => !a.IsDead && a.IsInWorld && a != infiltrator &&
						(!Info.CheckTargetsForVisibility || a.CanBeViewedByPlayer(player)) &&
						(!hasTargetTypes || targetTypes.Overlaps(a.GetEnabledTargetTypes())) &&
						a.IsTargetableBy(infiltrator) && infiltrates.Any(t => t.CanInfiltrateTarget(infiltrator, Target.FromActor(a))))
					.OrderBy(a => (a.CenterPosition - infiltrator.CenterPosition).LengthSquared)
					.WithPathFrom(infiltrator)
					.Take(3)
					.RandomOrDefault(world.LocalRandom);

				if (target == null)
					continue;

				var disguise = infiltrator.TraitOrDefault<Disguise>();
				var disguiseInfo = infiltrator.Info.TraitInfoOrDefault<DisguiseInfo>();
				if (disguise != null && disguiseInfo != null &&
					(!disguise.Disguised || !target.Owner.IsAlliedWith(disguise.AsPlayer)))
				{
					var disguiseTarget = world.Actors
						.Where(a => a.Owner == target.Owner && a != infiltrator && !a.IsDead && a.IsInWorld &&
							disguiseInfo.ValidRelationships.HasRelationship(player.RelationshipWith(a.Owner)) &&
							disguiseInfo.TargetTypes.Overlaps(a.GetEnabledTargetTypes()) &&
							(a.EffectiveOwner == null || !a.EffectiveOwner.Disguised) &&
							(!Info.CheckTargetsForVisibility || a.CanBeViewedByPlayer(player)) &&
							a.TraitsImplementing<ITooltip>().FirstEnabledTraitOrDefault() != null)
						.ClosestToIgnoringPath(infiltrator);

					if (disguiseTarget != null)
						bot.QueueOrder(new Order("Disguise", infiltrator, Target.FromActor(disguiseTarget), false));
				}

				bot.QueueOrder(new Order("Infiltrate", infiltrator, Target.FromActor(target), true));
				AIUtils.BotDebug("AI ({0}): Ordered {1} to infiltrate {2}", player.ClientIndex, infiltrator, target);
				activeInfiltrators.Add(infiltrator);
			}
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			infiltratingActors?.Dispose();
		}
	}
}
