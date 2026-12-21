#region Copyright & License Information
/**
 * Copyright (c) The OpenRA Combined Arms Developers (see CREDITS).
 * This file is part of OpenRA Combined Arms, which is free software.
 * It is made available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License,
 * or (at your option) any later version. For more information, see COPYING.
 */
#endregion

using System;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.CA.Traits
{
	[Flags]
	public enum BotOrderTriggers
	{
		None = 0,
		Attack = 1,
		Damage = 2,
		Heal = 4,
		Periodically = 8,
		BecomingIdle = 16
	}

	[Desc("Allow this actor to automatically issue orders to bot player and processed by " + nameof(ExternalBotOrdersManager))]
	public class IssueOrderToBotInfo : ConditionalTraitInfo
	{
		[Desc("Events leading to the actor issue order. Possible values are: None, Attack, Damage, Heal, Periodically, BecomingIdle.")]
		public readonly BotOrderTriggers OrderTrigger = BotOrderTriggers.Attack | BotOrderTriggers.Damage;

		[FieldLoader.Require]
		[Desc("Order name to issue.")]
		public readonly string OrderName = null;

		[Desc("Chance of an order attempt succeeding, as a percentage from 0 to 100.")]
		public readonly int OrderChance = 50;

		[Desc("Order's target range. Zero means the order is untargeted.")]
		public readonly WDist Range = WDist.Zero;

		[Desc("Should the player be the subject of the order (it is the actor by default).", "Can use this to issue support power order.")]
		public readonly bool IsIssuerOwner = false;

		[Desc("Affected player relationships.")]
		public readonly PlayerRelationship ValidRelationships = PlayerRelationship.Enemy;

		[Desc("Affected target types.")]
		public readonly BitSet<TargetableType> ValidTargets;

		[Desc("Unaffected target types. Overrides ValidTargets.")]
		public readonly BitSet<TargetableType> InvalidTargets;

		[Desc("Target the target actor's location instead of the actor.")]
		public readonly bool UseTargetLocation = true;

		[Desc("Ticks between queued orders, and before retrying an unsuccessful attempt.",
			"Queueing an order does not guarantee that it will execute.")]
		public readonly int OrderInterval = 2500;

		[Desc("Choose the closest, furthest, or a random target. Distance is measured horizontally between actor centers.")]
		public readonly ExternalBotOrderTargetDistance TargetDistance = ExternalBotOrderTargetDistance.Closest;

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			if (OrderChance < 0 || OrderChance > 100)
				throw new YamlException($"IssueOrderToBot.OrderChance on '{ai.Name}' must be between 0 and 100.");

			if (OrderInterval < 0)
				throw new YamlException($"IssueOrderToBot.OrderInterval on '{ai.Name}' must not be negative.");

			if (Range < WDist.Zero)
				throw new YamlException($"IssueOrderToBot.Range on '{ai.Name}' must not be negative.");

			if (TargetDistance != ExternalBotOrderTargetDistance.Closest && TargetDistance != ExternalBotOrderTargetDistance.Furthest && TargetDistance != ExternalBotOrderTargetDistance.Random)
				throw new YamlException($"IssueOrderToBot.TargetDistance on '{ai.Name}' must be Closest, Furthest, or Random.");
		}

		public override object Create(ActorInitializer init) { return new IssueOrderToBot(this); }
	}

	public class IssueOrderToBot : ConditionalTrait<IssueOrderToBotInfo>, INotifyAttack, ITick, INotifyDamage,
		INotifyCreated, INotifyOwnerChanged, INotifyBecomingIdle
	{
		int orderTicks;
		bool orderPending;
		ExternalBotOrdersManager orderManager;

		public IssueOrderToBot(IssueOrderToBotInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			orderManager = self.Owner.PlayerActor.Trait<ExternalBotOrdersManager>();
		}

		void TryIssueOrder(Actor self)
		{
			if (!orderManager.ManagerRunning || orderPending || orderTicks > 0 || orderManager.IsTraitDisabled)
				return;

			orderManager.AddEntryFromIssueOrderToBot(self, this);
			orderPending = true;
		}

		public void OrderAttemptProcessed()
		{
			orderPending = false;
			orderTicks = Info.OrderInterval;
		}

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (!orderManager.ManagerRunning || IsTraitDisabled || orderManager.IsTraitDisabled)
				return;

			if (Info.OrderTrigger.HasFlag(BotOrderTriggers.Attack))
				TryIssueOrder(self);
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void ITick.Tick(Actor self)
		{
			if (!orderManager.ManagerRunning || IsTraitDisabled || orderManager.IsTraitDisabled)
				return;

			if (orderTicks > 0)
				orderTicks--;

			if (orderTicks == 0 && Info.OrderTrigger.HasFlag(BotOrderTriggers.Periodically))
				TryIssueOrder(self);
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (!orderManager.ManagerRunning || IsTraitDisabled || orderManager.IsTraitDisabled)
				return;

			if (e.Damage.Value > 0 && Info.OrderTrigger.HasFlag(BotOrderTriggers.Damage))
				TryIssueOrder(self);

			if (e.Damage.Value < 0 && Info.OrderTrigger.HasFlag(BotOrderTriggers.Heal))
				TryIssueOrder(self);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			orderManager.RemoveEntryFromIssueOrderToBot(this);
			orderPending = false;
			orderManager = newOwner.PlayerActor.Trait<ExternalBotOrdersManager>();
		}

		void INotifyBecomingIdle.OnBecomingIdle(Actor self)
		{
			if (!orderManager.ManagerRunning || IsTraitDisabled || orderManager.IsTraitDisabled)
				return;

			if (Info.OrderTrigger.HasFlag(BotOrderTriggers.BecomingIdle))
				TryIssueOrder(self);
		}
	}
}
