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
using System.Collections.Generic;
using System.Linq;
using OpenRA;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.CA.Traits
{
	public enum ExternalBotOrderTargetDistance
	{
		Closest,
		Furthest,
		Random
	}

	[Desc("Allows the player to issue the orders from actors with " + nameof(IssueOrderToBot) + ". etc")]
	public class ExternalBotOrdersManagerInfo : ConditionalTraitInfo
	{
		public override object Create(ActorInitializer init) { return new ExternalBotOrdersManager(init.Self, this); }
	}

	public class ExternalBotOrdersManager : ConditionalTrait<ExternalBotOrdersManagerInfo>, IBotTick
	{
		readonly Dictionary<Actor, (Order Order, int Chance)> directEntries = new();
		readonly Dictionary<IssueOrderToBot, Actor> issueOrderToBotEntries = new();
		readonly List<Actor> randomCandidates = new();
		readonly World world;
		readonly Player player;

		public bool ManagerRunning { get; private set; }

		public ExternalBotOrdersManager(Actor self, ExternalBotOrdersManagerInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
			ManagerRunning = false;
		}

		// Use for proactive targeting.
		public bool IsPreferredTarget(Actor self, Actor a,
			PlayerRelationship validRelationships, BitSet<TargetableType> validTargets, BitSet<TargetableType> invalidTargets)
		{
			if (a == self || a == null || a.IsDead || !a.IsInWorld || !validRelationships.HasRelationship(self.Owner.RelationshipWith(a.Owner)))
				return false;

			var targetTypes = a.GetEnabledTargetTypes();
			return !targetTypes.IsEmpty && validTargets.Overlaps(targetTypes) && !invalidTargets.Overlaps(targetTypes);
		}

		public bool IsNotHiddenUnit(Actor self, Actor a)
		{
			return a.CanBeViewedByPlayer(self.Owner);
		}

		public void AddEntry(Actor issuer, Order order, int chance)
		{
			if (chance < 0 || chance > 100)
				throw new ArgumentOutOfRangeException(nameof(chance), "Chance must be between 0 and 100.");

			directEntries[issuer] = (order, chance);
		}

		public void AddEntryFromIssueOrderToBot(Actor issuer, IssueOrderToBot trait)
		{
			issueOrderToBotEntries[trait] = issuer;
		}

		public void RemoveEntryFromIssueOrderToBot(IssueOrderToBot trait)
		{
			issueOrderToBotEntries.Remove(trait);
		}

		public Order PhraseEntryFromIssueOrderToBot(Actor issuer, IssueOrderToBotInfo info)
		{
			if (issuer.IsDead || !issuer.IsInWorld || issuer.Owner != player || world.LocalRandom.Next(100) >= info.OrderChance)
				return null;

			var subject = info.IsIssuerOwner ? issuer.Owner.PlayerActor : issuer;
			var orderName = info.OrderName;
			if (info.IsIssuerOwner)
			{
				var power = issuer.TraitsImplementing<SupportPower>()
					.FirstOrDefault(p => p.Info.AllowMultiple && p.Info.OrderName == orderName);
				if (power != null)
					orderName += "_" + issuer.ActorID;
			}

			Order order = null;

			if (info.Range > WDist.Zero)
			{
				var validActors = world.FindActorsInCircle(issuer.CenterPosition, info.Range)
					.Where(a => IsPreferredTarget(issuer, a, info.ValidRelationships, info.ValidTargets, info.InvalidTargets) && IsNotHiddenUnit(issuer, a));

				Actor validActor = null;
				switch (info.TargetDistance)
				{
					case ExternalBotOrderTargetDistance.Closest:
						validActor = validActors.MinByOrDefault(a => (a.CenterPosition - issuer.CenterPosition).HorizontalLengthSquared);
						break;
					case ExternalBotOrderTargetDistance.Furthest:
						validActor = validActors.MaxByOrDefault(a => (a.CenterPosition - issuer.CenterPosition).HorizontalLengthSquared);
						break;
					case ExternalBotOrderTargetDistance.Random:
						randomCandidates.AddRange(validActors);
						validActor = randomCandidates.RandomOrDefault(world.LocalRandom);
						randomCandidates.Clear();
						break;
				}

				if (validActor == null)
					return null;

				if (info.UseTargetLocation)
					order = new Order(orderName, subject, Target.FromCell(world, validActor.Location), false);
				else
					order = new Order(orderName, subject, Target.FromActor(validActor), false);
			}

			return order ??= new Order(orderName, subject, false);
		}

		void IBotTick.BotTick(IBot bot)
		{
			// "ManagerRunning = true" means IBotTick is running, and the game is
			// 1. not a replay
			// 2. not saved game still loading
			// 3. the game running on the host where AI is enabled
			ManagerRunning = true;

			foreach (var entry in directEntries)
			{
				if (entry.Key.IsDead || !entry.Key.IsInWorld || entry.Key.Owner != player)
					continue;

				if (world.LocalRandom.Next(100) >= entry.Value.Chance)
					continue;

				bot.QueueOrder(entry.Value.Order);
			}

			directEntries.Clear();

			foreach (var entry in issueOrderToBotEntries)
			{
				var order = entry.Key.IsTraitDisabled ? null : PhraseEntryFromIssueOrderToBot(entry.Value, entry.Key.Info);
				if (order != null)
					bot.QueueOrder(order);

				entry.Key.OrderAttemptProcessed();
			}

			issueOrderToBotEntries.Clear();
		}
	}
}
