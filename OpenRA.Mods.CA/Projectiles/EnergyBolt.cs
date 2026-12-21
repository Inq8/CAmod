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
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.CA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.CA.Projectiles
{
	[Desc("A segmented energy bolt that travels between the firing actor and its target.")]
	public class EnergyBoltInfo : IProjectileInfo
	{
		[Desc("Projectile speed in WDist per tick along the straight line to the target.")]
		public readonly WDist Speed = new WDist(128);

		[Desc("Number of ticks for which the bolt is emitted before its tail follows the head.")]
		public readonly int Duration = 10;

		[Desc("Follow the target until the bolt impacts. If the target becomes invalid, use its last position.",
			"Has no effect when Reversed is enabled, because the impact is immediate.")]
		public readonly bool TrackTarget = false;

		[Desc("Impact immediately at the target, then travel back to the firing actor's muzzle.")]
		public readonly bool Reversed = false;

		[Desc("Maximum length of a segment along the straight center line. Zero disables segmentation.")]
		public readonly WDist SegmentLength = WDist.Zero;

		[Desc("Maximum distance a segment point can jitter per tick.")]
		public readonly WDist MaxJitterRate = WDist.Zero;

		[Desc("Maximum horizontal distance of a segment point from the center line.")]
		public readonly WDist MaxJitterHorizontal = WDist.Zero;

		[Desc("Maximum vertical distance of a segment point from the center line.")]
		public readonly WDist MaxJitterVertical = WDist.Zero;

		[Desc("Color of the beam.")]
		public readonly Color Color = Color.FromArgb(128, 255, 0, 0);

		[Desc("The width of the beam.")]
		public readonly WDist Width = new WDist(86);

		[Desc("The shape of the beam. Accepts values Cylindrical or Flat.")]
		public readonly BeamRenderableShape Shape = BeamRenderableShape.Cylindrical;

		[Desc("Equivalent to sequence ZOffset. Controls Z sorting.")]
		public readonly int ZOffset = 0;

		[Desc("Draw a second beam along the same segmented path.")]
		public readonly bool SecondaryBeam = false;

		[Desc("The width of the secondary beam.")]
		public readonly WDist SecondaryBeamWidth = new WDist(86);

		[Desc("The color of the secondary beam.")]
		public readonly Color SecondaryBeamColor = Color.Red;

		[Desc("Equivalent to sequence ZOffset. Controls Z sorting for the secondary beam.")]
		public readonly int SecondaryBeamZOffset = 0;

		[Desc("The shape of the secondary beam. Accepts values Cylindrical or Flat.")]
		public readonly BeamRenderableShape SecondaryBeamShape = BeamRenderableShape.Cylindrical;

		[Desc("Color of the screen-space glow halo, visible when weapon glow effects are enabled.")]
		public readonly Color? GlowColor = null;

		[Desc("Scale multiplier for the glow halo's radius. Set to 0 to disable the glow.")]
		public readonly float GlowScale = 0.3f;

		[Desc("Brightness-only multiplier for the glow halo.")]
		public readonly float GlowIntensity = 1.65f;

		public IProjectile Create(ProjectileArgs args)
		{
			if (Speed.Length <= 0 || Duration <= 0 ||
				SegmentLength.Length < 0 || MaxJitterRate.Length < 0 ||
				MaxJitterHorizontal.Length < 0 || MaxJitterVertical.Length < 0)
				throw new YamlException("EnergyBolt requires positive Speed and Duration, and non-negative segment and jitter distances.");

			return new EnergyBolt(this, args);
		}
	}

	public class EnergyBolt : IProjectile, ISync
	{
		readonly EnergyBoltInfo info;
		readonly ProjectileArgs args;
		readonly List<(int Horizontal, int Vertical)> jitter = new();

		[Sync]
		WPos source;

		[Sync]
		WPos target;

		[Sync]
		WPos headPos;

		[Sync]
		WPos tailPos;

		long ticks;
		bool impacted;
		bool reachedEnd;
		WPos[] points;

		public EnergyBolt(EnergyBoltInfo info, ProjectileArgs args)
		{
			this.info = info;
			this.args = args;
			source = args.Source;
			target = args.PassiveTarget;
			headPos = tailPos = info.Reversed ? target : source;
			points = new[] { headPos, headPos };

			if (info.Reversed)
				Impact();
		}

		public void Tick(World world)
		{
			if (info.Reversed && args.SourceActor.IsInWorld && !args.SourceActor.IsDead)
				source = args.CurrentSource();

			if (!impacted && info.TrackTarget && args.GuidedTarget.IsValidFor(args.SourceActor))
				target = args.Weapon.TargetActorCenter ? args.GuidedTarget.CenterPosition : args.GuidedTarget.Positions.ClosestToIgnoringPath(source);

			ticks++;
			var start = info.Reversed ? target : source;
			var end = info.Reversed ? source : target;
			var distance = (end - start).Length;
			var headDistance = reachedEnd ? distance : Math.Min(ticks * info.Speed.Length, distance);
			var tailDistance = Math.Min(Math.Max(ticks - info.Duration, 0) * info.Speed.Length, distance);

			headPos = distance == 0 ? end : WPos.Lerp(start, end, headDistance, distance);
			tailPos = distance == 0 ? end : WPos.Lerp(start, end, tailDistance, distance);

			if (headDistance >= distance)
			{
				reachedEnd = true;
				if (!impacted)
					Impact();
			}

			if (reachedEnd && tailDistance >= distance)
			{
				world.AddFrameEndTask(w => w.Remove(this));
				return;
			}

			UpdatePoints(start, end, distance, tailDistance, headDistance);
		}

		void Impact()
		{
			impacted = true;
			var warheadArgs = new WarheadArgs(args)
			{
				ImpactOrientation = new WRot(WAngle.Zero, Common.Util.GetVerticalAngle(source, target), args.Facing),
				ImpactPosition = target,
			};

			args.Weapon.Impact(Target.FromPos(target), warheadArgs);
		}

		void UpdatePoints(WPos start, WPos end, int distance, long tailDistance, long headDistance)
		{
			if (info.SegmentLength == WDist.Zero || distance == 0)
			{
				points = new[] { tailPos, headPos };
				return;
			}

			var segmentLength = info.SegmentLength.Length;
			var segmentCount = (int)(((long)distance - 1) / segmentLength);
			while (jitter.Count < segmentCount)
				jitter.Add((0, 0));

			if (info.MaxJitterRate.Length > 0 && (info.MaxJitterHorizontal.Length > 0 || info.MaxJitterVertical.Length > 0))
			{
				for (var i = 0; i < segmentCount; i++)
				{
					var angle = new WAngle(Game.CosmeticRandom.Next(1024));
					var step = Game.CosmeticRandom.Next(info.MaxJitterRate.Length) + 1;
					var horizontalStep = (long)step * angle.Cos() / 1024;
					var verticalStep = (long)step * angle.Sin() / 1024;
					if (horizontalStep == 0 && verticalStep == 0)
					{
						if (Math.Abs(angle.Cos()) >= Math.Abs(angle.Sin()))
							horizontalStep = Math.Sign(angle.Cos());
						else
							verticalStep = Math.Sign(angle.Sin());
					}

					var stepLength = new WVec((int)horizontalStep, (int)verticalStep, 0).Length;
					if (horizontalStep * horizontalStep + verticalStep * verticalStep > (long)step * step)
					{
						horizontalStep = horizontalStep * step / ((long)stepLength + 1);
						verticalStep = verticalStep * step / ((long)stepLength + 1);
					}

					var horizontal = jitter[i].Horizontal + horizontalStep;
					var vertical = jitter[i].Vertical + verticalStep;
					jitter[i] = ((int)Math.Max(-info.MaxJitterHorizontal.Length, Math.Min(horizontal, info.MaxJitterHorizontal.Length)),
						(int)Math.Max(-info.MaxJitterVertical.Length, Math.Min(vertical, info.MaxJitterVertical.Length)));
				}
			}

			var direction = end - start;
			var horizontalLength = Math.Sqrt(direction.HorizontalLengthSquared);
			WVec left;
			WVec up;
			if (horizontalLength == 0)
			{
				left = new WVec(1024, 0, 0);
				up = new WVec(0, 1024, 0);
			}
			else
			{
				var directionLength = Math.Sqrt(direction.LengthSquared);
				left = new WVec((int)(direction.Y * 1024.0 / horizontalLength), (int)(-direction.X * 1024.0 / horizontalLength), 0);
				up = new WVec(
					(int)(-direction.X / horizontalLength * direction.Z / directionLength * 1024),
					(int)(-direction.Y / horizontalLength * direction.Z / directionLength * 1024),
					(int)(horizontalLength * 1024 / directionLength));
			}

			var positions = new List<WPos> { tailPos };
			for (var i = 0; i < segmentCount; i++)
			{
				var segmentDistance = (long)(i + 1) * segmentLength;
				if (segmentDistance <= tailDistance || segmentDistance >= headDistance)
					continue;

				var offset = jitter[i];
				var displacement = new WVec(
					(int)(((long)left.X * offset.Horizontal + (long)up.X * offset.Vertical) / 1024),
					(int)(((long)left.Y * offset.Horizontal + (long)up.Y * offset.Vertical) / 1024),
					(int)(((long)left.Z * offset.Horizontal + (long)up.Z * offset.Vertical) / 1024));
				positions.Add(WPos.Lerp(start, end, segmentDistance, distance) + displacement);
			}

			positions.Add(headPos);
			points = positions.ToArray();
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (wr.World.FogObscures(tailPos) && wr.World.FogObscures(headPos))
				yield break;

			var verticalDiff = Math.Max(target.Y - source.Y, 0);
			yield return new SegmentedBeamRenderable(points, info.ZOffset + verticalDiff, info.Shape, info.Width,
				info.Color, info.GlowColor ?? info.Color, info.GlowScale, info.GlowIntensity);

			if (info.SecondaryBeam)
				yield return new SegmentedBeamRenderable(points, info.SecondaryBeamZOffset + verticalDiff,
					info.SecondaryBeamShape, info.SecondaryBeamWidth, info.SecondaryBeamColor,
					info.GlowColor ?? info.SecondaryBeamColor, info.GlowScale, info.GlowIntensity);
		}
	}
}
