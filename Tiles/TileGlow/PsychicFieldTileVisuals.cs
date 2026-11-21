using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.TileGlow
{
    public sealed partial class PsychicFieldTileVisuals : ModSystem
    {
        private const int Phases = 6, PhaseCapacity = 32768;
        // A sample's source: a barrier's slot, -1 for a gap between barriers, or this.
        private const int StaffAreaSource = -2;
        private sealed class TileKeyComparer : IEqualityComparer<long>
        {
            public bool Equals(long first, long second) => first == second;
            public int GetHashCode(long key)
            {
                uint mixed = unchecked((uint)(key >> 32) * 73856093u ^ (uint)key * 19349663u);
                return (int)(mixed ^ (mixed >> 16));
            }
        }
        private static readonly TileKeyComparer tileKeys = new();
        private struct Sample
        {
            internal int X, Y, Depth, Source;
            internal ulong SourceId;
            internal ulong GeometryTick, Tick;
            internal float Previous, Strength;
        }
        private static readonly Dictionary<long, Sample>[] samples = CreateSamples();
        private static Dictionary<long, Sample> scratch = new(1024, tileKeys);
        private static readonly HashSet<long> visited = new(4096, tileKeys);
        private static readonly List<Projectile> fields = new(12);
        private static readonly List<Rectangle> regions = new(16);
        private static readonly List<int> regionSources = new(16);
        private static readonly List<Sample>[] drawing = CreateDrawing();
        private struct MaterialCell
        {
            internal int X, Y, Shape;
            internal IceFrostMaterial.Grid Coverage;
            internal Texture2D Texture;
            internal Rectangle Frame;
        }
        private static readonly List<MaterialCell> materialCells = new(4096);
        private static ulong updated = ulong.MaxValue;
        private static bool active;
        internal static bool HasRetainedVisuals => active;
        private static int quads;
        private static Dictionary<long, Sample>[] CreateSamples()
        {
            var result = new Dictionary<long, Sample>[Phases];
            for (int i = 0; i < result.Length; i++) result[i] = new Dictionary<long, Sample>(1024, tileKeys);
            return result;
        }
        private static List<Sample>[] CreateDrawing()
        {
            var result = new List<Sample>[Phases];
            for (int i = 0; i < result.Length; i++) result[i] = new List<Sample>(512);
            return result;
        }
        private static long Key(int x, int y) => ((long)(uint)x << 32) | (uint)y;
        private static bool Loaded(int x, int y) => Main.netMode != NetmodeID.MultiplayerClient
            || Main.sectionManager != null && Main.sectionManager.TileLoaded(x, y);
        private static bool NeighborhoodLoaded(int x, int y) => Loaded(Math.Max(0, x - 3), Math.Max(0, y - 3))
            && Loaded(Math.Min(Main.maxTilesX - 1, x + 3), Math.Max(0, y - 3))
            && Loaded(Math.Max(0, x - 3), Math.Min(Main.maxTilesY - 1, y + 3))
            && Loaded(Math.Min(Main.maxTilesX - 1, x + 3), Math.Min(Main.maxTilesY - 1, y + 3));
        private static bool CurrentCoverage(Sample sample)
        {
            Vector2 point = new(sample.X * 16 + 8, sample.Y * 16 + 8);
            if (sample.Source >= 0)
            {
                Projectile p = Main.projectile[sample.Source];
                if (p.active && p.ModProjectile is PsychicFieldProjectile field && field.FieldId == sample.SourceId
                    && field.AppliesPsychicTiles
                    && (uint)p.owner < Main.maxPlayers && Main.player[p.owner].active && !Main.player[p.owner].dead
                    && Vector2.DistanceSquared(point, p.Center) <= PsychicFieldSystem.FieldRadius * PsychicFieldSystem.FieldRadius) return true;
            }
            return TestingStaffTileArea.TintsTile(sample.X, sample.Y) || PsychicFieldSystem.ContainsActiveCoverage(point);
        }
        private static float DepthStrength(int depth) => depth == 0 ? 1f : depth == 1 ? .55f : depth == 2 ? .18f : 0f;
        private static float Blend(Sample sample)
        {
            float progress = Math.Clamp((Main.GameUpdateCount - sample.Tick) / (float)Phases, 0f, 1f);
            return MathHelper.Lerp(sample.Previous, sample.Strength, progress);
        }
        internal static float StrengthAt(int x, int y)
        {
            if (!active || x < 0 || y < 0 || !samples[y % Phases].TryGetValue(Key(x, y), out Sample sample)) return 0f;
            float strength = Blend(sample);
            return strength > 0 && TileGlowManager.EligibleTile(x, y) && CurrentCoverage(sample) ? strength : 0f;
        }
        internal static float ThermalOpacity(int x, int y) => 1f - StrengthAt(x, y) * .6f;

        // DEBUG (the user, 2026-11-07): "the fire or ice effects will just take over
        // with the slight pinkish turn if the area is also psychic rather than actually
        // also showing the psychic effect too". Fire and ice keep their full strength
        // and lean this far toward pink; the psychic surface steps aside where they show.
        internal const float ThermalPinkTurn = .35f;
        internal static readonly Color FrostPink = new(255, 175, 230);
        internal static bool ThermalTakesOver => ThermalRework.Enabled;

        // 0 with no fire or ice on the tile, 1 once either is a quarter strong.
        internal static float ThermalTakeover(int x, int y)
        {
            float heat = TileHeatManager.HeatGlowAt(x, y);
            float frost = TileGlowManager.TryGetDrawSample(x, y, out Vector4 visual, out _) ? visual.W : 0f;
            return Math.Clamp(Math.Max(heat, frost) * 4f, 0f, 1f);
        }

        // How far a fire color turns pink here.
        internal static float ThermalPink(int x, int y) => FastStrengthAt(x, y) * ThermalPinkTurn;

        internal static Color PinkTurn(Color color, float amount) => amount <= 0f ? color : Color.Lerp(color, Pink(color), amount);

        // DEBUG: PinkTurn in whole numbers; amount is out of 256.
        internal static Color PinkTurnFast(Color color, int amount)
        {
            int r = color.R, g = color.G, b = color.B;
            int pinkG = Math.Min(255, (g * 115 + r * 56) >> 8), pinkB = Math.Min(255, b + (r * 169 >> 8));
            return TileMaterialColorMath.Pack(color.R, (byte)(g + ((pinkG - g) * amount >> 8)), (byte)(b + ((pinkB - b) * amount >> 8)), color.A);
        }

        // The frost material's tint: dimmed under psychic before, slightly pink in DEBUG.
        internal static Color FrostTint(int x, int y) => ThermalTakesOver
            ? Color.Lerp(Color.White, FrostPink, FastStrengthAt(x, y) * ThermalPinkTurn * 1.4f)
            : TileMaterialColorMath.Scale(Color.White, ThermalOpacity(x, y));

        // StrengthAt read from the dense grid the last prepare filled, when it is
        // fresh and covers the tile. The tile redraw asks this for every tile.
        internal static float FastStrengthAt(int x, int y)
        {
            if (!active) return 0f;
            int gx = x - strengthLeft, gy = y - strengthTop;
            if (Main.GameUpdateCount - strengthGridTick <= 2 && (uint)gx < (uint)strengthWidth && (uint)gy < (uint)strengthHeight)
                return strengthGrid[gy * strengthWidth + gx];
            return StrengthAt(x, y);
        }

        internal static Color Pink(Color molten)
            => TileMaterialColorMath.Pack(molten.R, (byte)Math.Min(255, molten.G * .45f + molten.R * .22f),
                (byte)Math.Min(255, molten.B + molten.R * .66f), molten.A);

        public override void PostUpdateEverything() => UpdateSamples();
        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Load() => LoadSurfaceCache();
        public override void Unload() { UnloadSurfaceCache(); Clear(); }
        private static void Clear()
        {
            surfaceCacheValid = psychicGpuValid = false;
            wallMaskWidth = 0;
            foreach (var phase in samples) phase.Clear();
            foreach (var phase in drawing) phase.Clear();
            materialCells.Clear();
            PsychicFieldTileGeometry.Clear();
            scratch.Clear(); visited.Clear(); fields.Clear(); regions.Clear(); regionSources.Clear(); active = false; updated = ulong.MaxValue;
            PsychicReserveDiagnostics.RecordTiles(0, 0); PsychicReserveDiagnostics.RecordTileQuads(0);
        }
        internal static void UpdateSamples()
        {
            if (Main.dedServ || Main.gameMenu) { if (active) Clear(); return; }
            if (updated == Main.GameUpdateCount) return;
            updated = Main.GameUpdateCount;
            PsychicFieldSystem.CopyActiveFields(fields);
            // A Testing Staff barrier with its psychic tiles turned off tints
            // nothing. Gaps are only filled while every barrier tints, since the
            // gap geometry is shared with the barriers' own field clusters.
            bool allTint = KeepTintingFields(fields);
            Rectangle staffArea = TestingStaffTileArea.PsychicTileBounds;
            if (fields.Count == 0 && staffArea.IsEmpty) { if (active) Clear(); return; }
            active = true;
            using var measurement = PsychicReserveDiagnostics.MeasureTileUpdate();
            int phase = (int)(updated % Phases);
            var previous = samples[phase]; scratch.Clear(); visited.Clear();
            drawing[phase].Clear(); regions.Clear(); regionSources.Clear();
            TileGlowManager.GetViewBounds(48, out int viewLeft, out int viewTop, out int viewRight, out int viewBottom);
            foreach (Projectile field in fields)
            {
                Vector2 center = field.Center;
                if (!float.IsFinite(center.X) || !float.IsFinite(center.Y)) continue;
                float radius = PsychicFieldSystem.FieldRadius;
                int left = (int)Math.Floor((center.X - radius) / 16), top = (int)Math.Floor((center.Y - radius) / 16);
                int right = (int)Math.Ceiling((center.X + radius) / 16), bottom = (int)Math.Ceiling((center.Y + radius) / 16);
                regions.Add(new Rectangle(left, top, right - left + 1, bottom - top + 1));
                regionSources.Add(field.whoAmI);
            }
            if (allTint) PsychicFieldSystem.AppendGapTileBounds(regions);
            while (regionSources.Count < regions.Count) regionSources.Add(-1);
            if (!staffArea.IsEmpty) { regions.Add(staffArea); regionSources.Add(StaffAreaSource); }
            for (int regionIndex = 0; regionIndex < regions.Count; regionIndex++)
            {
                Rectangle region = regions[regionIndex];
                int sourceIndex = regionSources[regionIndex];
                Projectile source = sourceIndex >= 0 ? Main.projectile[sourceIndex] : null;
                bool gap = sourceIndex == -1;
                int left = Math.Max(viewLeft, region.Left), right = Math.Min(viewRight, region.Right - 1);
                int top = Math.Max(viewTop, region.Top), bottom = Math.Min(viewBottom, region.Bottom - 1);
                top += (phase - top % Phases + Phases) % Phases;
                for (int y = top; y <= bottom; y += Phases)
                {
                int rowLeft = left, rowRight = right;
                if (source != null)
                {
                    double dy = y * 16d + 8 - source.Center.Y, radius = PsychicFieldSystem.FieldRadius;
                    double squared = radius * radius - dy * dy;
                    if (squared < 0) continue;
                    double reach = Math.Sqrt(squared);
                    rowLeft = Math.Max(left, (int)Math.Ceiling((source.Center.X - reach - 8) / 16));
                    rowRight = Math.Min(right, (int)Math.Floor((source.Center.X + reach - 8) / 16));
                }
                for (int x = rowLeft; x <= rowRight; x++)
                {
                    long key = Key(x, y);
                    if (visited.Count >= PhaseCapacity || !visited.Add(key) || !Loaded(x, y)
                        || !TileGlowManager.EligibleTile(x, y)) continue;
                    if (gap && !PsychicFieldSystem.ContainsActiveCoverage(new Vector2(x * 16 + 8, y * 16 + 8))) continue;
                    bool existed = previous.TryGetValue(key, out Sample sample);
                    if (!existed || updated - sample.GeometryTick >= 30)
                    {
                        if (!NeighborhoodLoaded(x, y)) continue;
                        sample.Depth = PsychicFieldTileGeometry.Depth(x, y, out sample.GeometryTick);
                    }
                    sample.Previous = existed ? Blend(sample) : 0f;
                    sample.Strength = DepthStrength(sample.Depth); sample.Tick = updated; sample.X = x; sample.Y = y;
                    sample.Source = sourceIndex; sample.SourceId = source?.ModProjectile is PsychicFieldProjectile psychic ? psychic.FieldId : 0;
                    if (sample.Strength > 0 || sample.Previous > 0)
                    {
                        Vector2 point = new(x * 16 + 8, y * 16 + 8);
                        if (gap) foreach (Projectile field in fields)
                            if (Vector2.DistanceSquared(point, field.Center) <= PsychicFieldSystem.FieldRadius * PsychicFieldSystem.FieldRadius)
                            { sample.Source = field.whoAmI; sample.SourceId = ((PsychicFieldProjectile)field.ModProjectile).FieldId; break; }
                        drawing[phase].Add(sample);
                    }
                    scratch[key] = sample;
                }
                }
            }
            samples[phase] = scratch; scratch = previous;
            int total = 0;
            foreach (var list in drawing) total += list.Count;
            PsychicReserveDiagnostics.RecordTiles(visited.Count, total);
            fields.Clear();
        }

        public override void PostDrawTiles()
        {
            if (!active || Main.dedServ || Main.gameMenu) return;
            using var measurement = PsychicReserveDiagnostics.MeasureTileDraw();
            // DEBUG: the graphics card draws the refreshed quads (PsychicFieldTileVisuals.Gpu.cs).
            if (TryDrawPsychicGpu()) return;
            // Fast mode reuses the cached surface image (PsychicFieldTileVisuals.Cache.cs).
            if (TryDrawSurfaceCache()) return;
            quads = 0;
            TileBatch batch = Main.tileBatch;
            try
            {
                PrepareMaterial(16);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
                try { DrawMaterial(batch, false, Main.screenPosition); DrawMaterial(batch, true, Main.screenPosition); }
                finally { using var flush = PsychicReserveDiagnostics.MeasureTileFlush(); batch.End(); }
            }
            finally { materialCells.Clear(); PsychicReserveDiagnostics.RecordTileQuads(quads); }
        }

        // The strengths of every drawn sample in and around the view are read
        // once into a dense array per prepare, so each cell's nine
        // neighbor reads are array reads instead of a dictionary lookup, tile
        // checks and a coverage check each. A coordinate with no drawn sample
        // reads 0, which is what StrengthAt returns for it.
        private static float[] strengthGrid = Array.Empty<float>();
        private static int strengthLeft, strengthTop, strengthWidth, strengthHeight;
        private static ulong strengthGridTick = ulong.MaxValue;

        private static void FillStrengthGrid(int left, int top, int right, int bottom)
        {
            strengthGridTick = Main.GameUpdateCount;
            // One tile of border so the neighbors of edge cells are covered.
            strengthLeft = left - 1; strengthTop = top - 1;
            strengthWidth = right - left + 3; strengthHeight = bottom - top + 3;
            int length = strengthWidth * strengthHeight;
            if (strengthGrid.Length < length) strengthGrid = new float[length];
            else Array.Clear(strengthGrid, 0, length);
            foreach (var phase in drawing)
            foreach (Sample sample in phase)
            {
                int gx = sample.X - strengthLeft, gy = sample.Y - strengthTop;
                if ((uint)gx >= (uint)strengthWidth || (uint)gy >= (uint)strengthHeight) continue;
                strengthGrid[gy * strengthWidth + gx] = StrengthAt(sample.X, sample.Y);
            }
        }

        private static float GridStrength(int x, int y)
        {
            int gx = x - strengthLeft, gy = y - strengthTop;
            return (uint)gx < (uint)strengthWidth && (uint)gy < (uint)strengthHeight ? strengthGrid[gy * strengthWidth + gx] : 0f;
        }

        // MaterialGrid on the dense strengths, in the same order of additions.
        private static IceFrostMaterial.Grid MaterialGridFromStrengths(int x, int y)
        {
            float c = GridStrength(x, y), l = GridStrength(x - 1, y), r = GridStrength(x + 1, y);
            float t = GridStrength(x, y - 1), b = GridStrength(x, y + 1);
            return new IceFrostMaterial.Grid
            {
                Center = c * .8f,
                Edges = new Vector4(c + l, c + r, c + t, c + b) * .4f,
                Corners = new Vector4(c + l + t + GridStrength(x - 1, y - 1),
                    c + r + t + GridStrength(x + 1, y - 1), c + l + b + GridStrength(x - 1, y + 1),
                    c + r + b + GridStrength(x + 1, y + 1)) * .2f
            };
        }

        private static void PrepareMaterial(int viewMargin)
        {
            using var measurement = PsychicReserveDiagnostics.MeasureTilePrepare();
            materialCells.Clear();
            TileGlowManager.GetViewBounds(viewMargin, out int left, out int top, out int right, out int bottom);
            FillStrengthGrid(left, top, right, bottom);
            bool cheaper = ThermalRework.Second;
            foreach (var phase in drawing)
            foreach (Sample sample in phase)
            {
                if (sample.X < left || sample.Y < top || sample.X > right || sample.Y > bottom
                    || !Loaded(sample.X, sample.Y) || !cheaper && !TileGlowManager.EligibleTile(sample.X, sample.Y)) continue;
                // DEBUG: the grid just filled already holds this sample's blend,
                // 0 when it is not eligible or covered.
                if (cheaper ? GridStrength(sample.X, sample.Y) * .8f <= 1f / 255
                    : Blend(sample) * .8f <= 1f / 255 || !CurrentCoverage(sample)) continue;
                Tile tile = Main.tile[sample.X, sample.Y];
                if (!Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]
                    || Main.tileFrameImportant[tile.TileType] || TileID.Sets.NotReallySolid[tile.TileType]) continue;
                float keep = ThermalTakesOver ? 1f - ThermalTakeover(sample.X, sample.Y) : 1f;
                if (keep <= 0f) continue;
                if (!TileHeatManager.TryGetMoltenTerrainTexture(tile, sample.X, sample.Y, out Texture2D texture, out Rectangle frame)) texture = null;
                IceFrostMaterial.Grid coverage = MaterialGridFromStrengths(sample.X, sample.Y);
                if (keep < 1f) coverage = new IceFrostMaterial.Grid { Center = coverage.Center * keep,
                    Edges = coverage.Edges * keep, Corners = coverage.Corners * keep };
                materialCells.Add(new MaterialCell { X = sample.X, Y = sample.Y,
                    Shape = tile.IsHalfBlock ? 5 : (int)tile.Slope,
                    Coverage = coverage,
                    Texture = texture, Frame = frame });
            }
        }

        // origin: world position drawn at (0,0). The screen position for the
        // direct path; the cached image's top-left corner for the fast path.
        private static void DrawMaterial(TileBatch batch, bool relief, Vector2 origin)
        {
            using var measurement = PsychicReserveDiagnostics.MeasureTileMaterial(relief);
            Span<Color> colors = stackalloc Color[9];
            int tick = (int)Main.GameUpdateCount;
            uint colorEpoch = TileHeatManager.BeginMoltenVertexColors();
            foreach (MaterialCell cell in materialCells)
            {
                if (relief && cell.Texture == null) continue;
                Texture2D texture = relief ? cell.Texture : TextureAssets.MagicPixel.Value;
                Rectangle frame = relief ? cell.Frame : new Rectangle(0, 0, 1, 1);
                IceFrostMaterial.Grid coverage = cell.Coverage;
                for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3; x++)
                    colors[y * 3 + x] = TileMaterialColorMath.Scale(Pink(relief ? TileHeatManager.MoltenTerrainRelief(coverage.At(x, y))
                        : TileHeatManager.MoltenTerrainVertex(coverage.At(x, y), cell.X * 16 + x * 8, cell.Y * 16 + y * 8, tick, colorEpoch)), .78f);
                Vector2 position = new Vector2(cell.X * 16, cell.Y * 16) - origin;
                if (TileMaterialDraw.TryDrawUniform(batch, texture, position, frame, cell.Shape, relief, colors, out int merged))
                { quads += merged; continue; }
                // DEBUG (2026-11-19): one quad for a smoothly lit tile.
                if (ThermalRework.Second && TileMaterialDraw.TryDrawSmooth(batch, texture, position, frame, cell.Shape, colors, out merged))
                { quads += merged; continue; }
                ReadOnlySpan<Rectangle> runs = TileHeatManager.MoltenTerrainRuns(cell.Shape);
                ReadOnlySpan<VertexColors> cached = TileMaterialColors.ForRuns(cell.Shape, colors);
                for (int runIndex = 0; runIndex < runs.Length; runIndex++)
                {
                    Rectangle run = runs[runIndex];
                    var tint = cached.IsEmpty ? new VertexColors(TileHeatManager.SampleMoltenTerrainColor(colors, run.Left, run.Top),
                        TileHeatManager.SampleMoltenTerrainColor(colors, run.Right, run.Top),
                        TileHeatManager.SampleMoltenTerrainColor(colors, run.Right, run.Bottom),
                        TileHeatManager.SampleMoltenTerrainColor(colors, run.Left, run.Bottom)) : cached[runIndex];
                    if (!TileMaterialDraw.HasColor(in tint)) continue;
                    Rectangle source = relief ? new Rectangle(frame.X + run.X, frame.Y + run.Y, run.Width, run.Height) : frame;
                    TileMaterialBatch.Draw(batch, texture, new Vector4(position.X + run.X, position.Y + run.Y, run.Width, run.Height), source, tint);
                    quads++;
                }
            }
        }
    }
}
