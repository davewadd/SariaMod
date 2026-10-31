using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Liquid;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterSummonLiquidSurface : ModSystem
    {
        public override void Load()
        {
            if (Main.dedServ) return;
            IL.Terraria.GameContent.Liquid.LiquidRenderer.InternalDraw += PatchLiquidDraw;
            IL.Terraria.Main.oldDrawWater += PatchLegacyDraw;
        }

        public override void Unload()
        {
            if (Main.dedServ) return;
            IL.Terraria.GameContent.Liquid.LiquidRenderer.InternalDraw -= PatchLiquidDraw;
            IL.Terraria.Main.oldDrawWater -= PatchLegacyDraw;
        }

        private static void PatchLiquidDraw(ILContext il)
        {
            var type = new VariableDefinition(il.Import(typeof(int)));
            il.Body.Variables.Add(type);
            var cursor = new ILCursor(il);
            int types = 0;
            while (cursor.TryGotoNext(MoveType.After, instruction => instruction.OpCode == OpCodes.Ldfld
                && instruction.Operand is Mono.Cecil.FieldReference field
                && field.DeclaringType.Name == "LiquidDrawCache" && field.Name == "Type"))
            {
                cursor.Emit(OpCodes.Dup);
                cursor.Emit(OpCodes.Stloc, type);
                types++;
            }
            cursor.Index = 0;
            if (types == 0 || !cursor.TryGotoNext(MoveType.Before, instruction => instruction.MatchCallvirt<TileBatch>("Draw")))
                throw new InvalidOperationException("The native liquid surface draw was not found.");
            cursor.Remove();
            cursor.Emit(OpCodes.Ldarg_2);
            cursor.Emit(OpCodes.Ldloc, type);
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, il.Import(typeof(LiquidRenderer).GetField("_animationFrame",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)));
            cursor.EmitDelegate<Action<TileBatch, Texture2D, Vector2, Rectangle?, VertexColors, Vector2, float, SpriteEffects, Vector2, int, int>>(DrawSurface);
            WaterSummonDiagnostics.RecordNativeLiquidHooks(false, 1);
        }

        private static void PatchLegacyDraw(ILContext il)
        {
            var cursor = new ILCursor(il);
            int draws = 0;
            while (cursor.TryGotoNext(MoveType.Before, instruction => instruction.MatchCallvirt<SpriteBatch>("Draw")))
            {
                cursor.Remove();
                cursor.EmitDelegate<Action<SpriteBatch, Texture2D, Vector2, Rectangle?, Color, float, Vector2, float, SpriteEffects, float>>(DrawLegacySurface);
                draws++;
            }
            if (draws == 0) throw new InvalidOperationException("The legacy liquid surface draws were not found.");
            WaterSummonDiagnostics.RecordNativeLiquidHooks(true, draws);
        }

        internal static void DrawSurface(TileBatch batch, Texture2D texture, Vector2 position, Rectangle? source,
            VertexColors colors, Vector2 origin, float scale, SpriteEffects effects, Vector2 drawOffset, int liquidType, int frame)
        {
            if (!source.HasValue || liquidType == LiquidID.Lava || scale != 1f || origin != Vector2.Zero || effects != SpriteEffects.None)
            { batch.Draw(texture, position, source, colors, origin, scale, effects); return; }
            Rectangle edge = source.Value;
            int row = edge.Y >= 1280 ? edge.Y - 1280 : edge.Y % 80;
            if (row >= 48)
            { batch.Draw(texture, position, source, colors, origin, scale, effects); return; }
            Vector2 world = position - drawOffset;
            float tl = WaterBallLiquidSystem.GetNativeSurfaceBlend(world);
            float tr = WaterBallLiquidSystem.GetNativeSurfaceBlend(world + new Vector2(edge.Width, 0));
            float bl = WaterBallLiquidSystem.GetNativeSurfaceBlend(world + new Vector2(0, edge.Height));
            float br = WaterBallLiquidSystem.GetNativeSurfaceBlend(world + new Vector2(edge.Width, edge.Height));
            if (Math.Max(Math.Max(tl, tr), Math.Max(bl, br)) <= 0f)
            { batch.Draw(texture, position, source, colors, origin, scale, effects); return; }
            Rectangle interior = new Rectangle(16 + edge.X % 16, frame * 80 + 48 + row % 16, edge.Width, edge.Height);
            VertexColors submerged = colors, exposed = colors;
            submerged.TopLeftColor *= tl; submerged.TopRightColor *= tr;
            submerged.BottomLeftColor *= bl; submerged.BottomRightColor *= br;
            // Feather the native liquid's fill as well as removing its bright edge.
            // Otherwise its untextured opacity step still cuts a straight line through the field.
            bool topEdge = row < 16 || (row < 32 && edge.X >= 16 && edge.X < 32);
            if (topEdge) { submerged.TopLeftColor = Color.Transparent; submerged.TopRightColor = Color.Transparent; }
            if (edge.X < 16) { submerged.TopLeftColor = Color.Transparent; submerged.BottomLeftColor = Color.Transparent; }
            if (edge.X >= 32) { submerged.TopRightColor = Color.Transparent; submerged.BottomRightColor = Color.Transparent; }
            exposed.TopLeftColor *= 1f - tl; exposed.TopRightColor *= 1f - tr;
            exposed.BottomLeftColor *= 1f - bl; exposed.BottomRightColor *= 1f - br;
            // Both samples use the actual style texture, including modded colors and animation.
            batch.Draw(texture, position, interior, submerged, origin, scale, effects);
            if (Math.Min(Math.Min(tl, tr), Math.Min(bl, br)) < 1f)
                batch.Draw(texture, position, edge, exposed, origin, scale, effects);
            WaterSummonDiagnostics.RecordNativeLiquidSurface(liquidType, edge, world, false);
        }

        internal static void DrawLegacySurface(SpriteBatch batch, Texture2D texture, Vector2 position, Rectangle? source,
            Color color, float rotation, Vector2 origin, float scale, SpriteEffects effects, float depth)
        {
            if (!source.HasValue || source.Value.Y >= 4 || texture == TextureAssets.Liquid[LiquidID.Lava].Value
                || rotation != 0f || scale != 1f || origin != Vector2.Zero || effects != SpriteEffects.None)
            { batch.Draw(texture, position, source, color, rotation, origin, scale, effects, depth); return; }
            Rectangle edge = source.Value;
            Vector2 world = position + Main.screenPosition - (Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange));
            float left = WaterBallLiquidSystem.GetNativeSurfaceBlend(world);
            float right = WaterBallLiquidSystem.GetNativeSurfaceBlend(world + new Vector2(edge.Width, 0));
            if (Math.Max(left, right) <= 0f)
            { batch.Draw(texture, position, source, color, rotation, origin, scale, effects, depth); return; }
            Rectangle interior = new Rectangle(edge.X % 18, 4 + edge.Y, edge.Width, edge.Height);
            bool fullyJoined = Math.Min(left, right) >= 1f;
            int width = fullyJoined ? edge.Width : 1;
            for (int x = 0; x < edge.Width; x += width)
            {
                // Legacy SpriteBatch has one color per quad, so short strips feather both axes.
                for (int y = 0; y < edge.Height; y++)
                {
                    float amount = fullyJoined ? 1f : WaterBallLiquidSystem.GetNativeSurfaceBlend(world + new Vector2(x + .5f, y + .5f));
                    Rectangle bodyColumn = new Rectangle(interior.X + x, interior.Y + y, width, 1);
                    Rectangle edgeColumn = new Rectangle(edge.X + x, edge.Y + y, width, 1);
                    Vector2 at = position + new Vector2(x, y);
                    float fill = (y + .5f) / edge.Height;
                    if (amount > 0f) batch.Draw(texture, at, bodyColumn, color * (amount * fill), rotation, origin, scale, effects, depth);
                    if (amount < 1f) batch.Draw(texture, at, edgeColumn, color * (1f - amount), rotation, origin, scale, effects, depth);
                }
            }
            WaterSummonDiagnostics.RecordNativeLiquidSurface(-1, edge, world, true);
        }
    }
}
