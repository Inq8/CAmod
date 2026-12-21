#region Copyright & License Information
/**
 * Copyright (c) The OpenRA Combined Arms Developers (see CREDITS).
 * This file is part of OpenRA Combined Arms, which is free software.
 * It is made available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License,
 * or (at your option) any later version. For more information, see COPYING.
 */
#endregion

using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;

namespace OpenRA.Mods.CA.Graphics
{
	public class SegmentedBeamRenderable : IRenderable, IFinalizedRenderable
	{
		readonly WPos[] points;
		readonly BeamRenderableShape shape;
		readonly WDist width;
		readonly Color color;
		readonly Color glowColor;
		readonly float glowScale;
		readonly float glowIntensity;

		public SegmentedBeamRenderable(WPos[] points, int zOffset, BeamRenderableShape shape, WDist width, Color color,
			Color glowColor, float glowScale, float glowIntensity)
		{
			this.points = points;
			ZOffset = zOffset;
			this.shape = shape;
			this.width = width;
			this.color = color;
			this.glowColor = glowColor;
			this.glowScale = glowScale;
			this.glowIntensity = glowIntensity;
		}

		public WPos Pos => points[0];
		public int ZOffset { get; }
		public bool IsDecoration => true;

		public IRenderable WithZOffset(int newOffset)
		{
			return new SegmentedBeamRenderable(points, newOffset, shape, width, color, glowColor, glowScale, glowIntensity);
		}

		public IRenderable OffsetBy(in WVec vec)
		{
			var offset = vec;
			return new SegmentedBeamRenderable(points.Select(p => p + offset).ToArray(), ZOffset, shape, width, color,
				glowColor, glowScale, glowIntensity);
		}

		public IRenderable AsDecoration() { return this; }

		public IFinalizedRenderable PrepareRender(WorldRenderer wr) { return this; }

		public void Render(WorldRenderer wr)
		{
			if (Game.Settings.Graphics.WeaponPostfx && glowScale > 0f && points.Length > 1 && points[0] != points[^1])
				wr.World.WorldActor.TraitOrDefault<GlowRenderer>()
					?.RegisterGlow(points[0], points[^1], glowColor, glowScale, intensity: glowIntensity);

			var screenWidth = wr.ScreenVector(new WVec(width, WDist.Zero, WDist.Zero))[0];
			for (var i = 1; i < points.Length; i++)
			{
				var start = points[i - 1];
				var end = points[i];
				var length = end - start;
				var vecLength = length.Length;
				if (vecLength == 0)
					continue;

				if (shape == BeamRenderableShape.Flat)
				{
					var divisor = 2L * vecLength;
					var delta = new WVec((int)((long)length.X * width.Length / divisor),
						(int)((long)length.Y * width.Length / divisor),
						(int)((long)length.Z * width.Length / divisor));
					var corner = new WVec(-delta.Y, delta.X, delta.Z);
					Game.Renderer.WorldRgbaColorRenderer.FillRect(
						wr.Screen3DPosition(start - corner), wr.Screen3DPosition(start + corner),
						wr.Screen3DPosition(end + corner), wr.Screen3DPosition(end - corner), color);
				}
				else
				{
					var screenStart = wr.Screen3DPosition(start);
					var screenEnd = wr.Screen3DPosition(end);
					if (screenStart.X != screenEnd.X || screenStart.Y != screenEnd.Y)
						Game.Renderer.WorldRgbaColorRenderer.DrawLine(screenStart, screenEnd, screenWidth, color);
				}
			}
		}

		public void RenderDebugGeometry(WorldRenderer wr) { }
		public Rectangle ScreenBounds(WorldRenderer wr) { return Rectangle.Empty; }
	}
}
