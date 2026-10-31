using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using Terraria;
using GameMain = Terraria.Main;

internal static partial class NpcBodySpriteRuntimeTests
{
    private static readonly List<Submission> statusSubmissions = new();
    private static bool collectStatusSubmissions = true;

    private static void RecordStatusPush(PushRecorder original, SpriteBatch self, Texture2D texture,
        float sx, float sy, float sw, float sh, float dx, float dy, float dw, float dh,
        Color color, float ox, float oy, float sin, float cos, float depth, byte effects)
    {
        original(self, texture, sx, sy, sw, sh, dx, dy, dw, dh, color, ox, oy, sin, cos, depth, effects);
        if (collectStatusSubmissions) statusSubmissions.Add(last);
    }

    private static void StatusVisualCoverage(GameMain main, SpriteBatch batch, NPC npc, Texture2D texture, Vector2 screenPosition)
    {
        Type visuals = Capture.Assembly.GetType("SariaMod.BurningBodyFlameVisuals", true);
        Type maskType = visuals.GetNestedType("SpriteAlphaMask", All);
        MethodInfo getState = visuals.GetMethod("GetNPCStatusAttachments", All);
        var dropScale = (Func<NPC, bool, int, float>)visuals.GetMethod("GetNPCIceGoreScale", All)
            .CreateDelegate(typeof(Func<NPC, bool, int, float>));
        MethodInfo draw = visuals.GetMethod("DrawNPCFlameAttachments", All);
        MethodInfo reset = visuals.GetMethod("ResetNPCIceGoreVariants", All);
        FieldInfo stateField = visuals.GetField("NpcAttachments", All);
        FieldInfo flameField = visuals.GetField("cachedFlameTexture", All);
        Texture2D flameTexture = Fake<Texture2D>();
        Set(flameTexture, "<Width>k__BackingField", 64);
        Set(flameTexture, "<Height>k__BackingField", 384);
        object oldFlame = flameField.GetValue(null);
        Rectangle oldFrame = npc.frame;
        var oldBody = nativeBody;
        byte[] alpha = Enumerable.Repeat((byte)255, 128 * 96).ToArray();
        object mask = Activator.CreateInstance(maskType, All, null,
            new object[] { true, alpha, 128, new Rectangle(0, 0, 128, 96),
                new List<Vector2> { new(64, 48) } }, null);
        Rectangle frame = new(0, 0, 128, 96);
        MethodInfo push = typeof(SpriteBatch).GetMethod("PushSprite", All);
        PushHook recorder = RecordStatusPush;
        object firstState = null;
        try
        {
            reset.Invoke(null, new object[] { npc.whoAmI });
            flameField.SetValue(null, flameTexture);
            HookEndpointManager.Add(push, recorder);
            foreach (SpriteEffects effects in new[] { SpriteEffects.None, SpriteEffects.FlipHorizontally,
                SpriteEffects.FlipVertically, SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically })
            foreach (float rotation in new[] { 0.73f, -1.2f, MathF.PI })
            {
                npc.frame = frame;
                nativeBody = (_, b, n, _, s) =>
                {
                    b.Draw(texture, new Vector2(80, 120), n.frame, Color.White, rotation, new Vector2(64, 48),
                        new Vector2(1.4f, 0.8f), effects, 0f);
                    Submission body = last;
                    object state = getState.Invoke(null, new object[] { n, n.frame, mask, new Vector2(1.4f, 0.8f), 0 });
                    if (firstState == null) firstState = state;
                    Check(ReferenceEquals(firstState, state), "ice/fire retain one shared patch layout across flips and animation source changes");
                    Array attachments = (Array)state.GetType().GetField("Attachments", All).GetValue(state);
                    int broad = 0;
                    foreach (object attachment in attachments)
                        if ((bool)attachment.GetType().GetField("Large", All).GetValue(attachment)) broad++;
                    foreach (bool large in new[] { false, true })
                    {
                        float[] sizes = attachments.Cast<object>().Where(a => (bool)a.GetType().GetField("Large", All).GetValue(a) == large)
                            .Select(a => (float)a.GetType().GetField("Scale", All).GetValue(a)).ToArray();
                        for (int i = 0; i < sizes.Length; i++)
                            Check(Math.Abs(dropScale(n, large, i) - sizes[i]) < .00001f,
                                "dropped ice uses the exact fitted chilled attachment scale for its artwork");
                    }
                    statusSubmissions.Clear();
                    draw.Invoke(null, new object[] { n, b, s, n.frame, mask, new Vector2(1.4f, 0.8f), state, 1f });
                    Check(broad > 0 && statusSubmissions.Count == attachments.Length + 2 * broad
                        && statusSubmissions.Count > 3, "large body patches draw three-flame clusters beyond the old three-flame count");
                    Check(statusSubmissions.All(p => ReferenceEquals(p.Texture, flameTexture)), "clusters submit only flame artwork");
                    Check(statusSubmissions.All(p => Math.Abs(p.Sin) < 0.00001f
                        && Math.Abs(p.Cos - 1f) < 0.00001f), "all flames stay upright for every body rotation and flip combination");
                    Check(statusSubmissions.All(p => (p.Effects & 2) == 2),
                        "flame artwork keeps its upward orientation independently of body mirroring");
                    int firstFlame = 0;
                    foreach (object attachment in attachments)
                    {
                        Vector2 point = (Vector2)attachment.GetType().GetField("Position", All).GetValue(attachment);
                        Submission flame = statusSubmissions[firstFlame];
                        Vector2 flameBase = flame.NativePoint(new Vector2(flame.Sw * flame.Texture.Width * 0.5f, 0f), s);
                        Vector2 flameTip = flame.NativePoint(new Vector2(flame.Sw * flame.Texture.Width * 0.5f,
                            flame.Sh * flame.Texture.Height), s);
                        Near(flameBase, body.NativePoint(point, s), "upright flame base stays on its native rotated body anchor");
                        Check(Math.Abs(flameTip.X - flameBase.X) < 0.0001f && flameTip.Y < flameBase.Y,
                            "flame extends upward from the unchanged attachment base");
                        firstFlame += (bool)attachment.GetType().GetField("Large", All).GetValue(attachment) ? 3 : 1;
                    }
                    Check(statusSubmissions.Select(p => MathF.Round(Math.Abs(p.Dw), 3)).Distinct().Count() > 1,
                        "the same enemy receives varied flame sizes");
                    Check(statusSubmissions.Select(p => p.Sy).Distinct().Count() > 1,
                        "flames in the same cluster use staggered animation frames");
                };
                invokeDraw(main, batch, npc, false, screenPosition);
                frame.Y = frame.Y == 0 ? 96 : 0;
            }
            CheckSavedStatusPatterns(npc, texture, mask, frame, getState, firstState);
            CheckFrozenStateAndTransparency(visuals, firstState, frame, mask);
            CheckFrozenNativeSpriteDraw(main, batch, npc, texture, screenPosition);
            CheckCanonicalStatusPatterns(npc, visuals, maskType, getState);
            CheckIceGoreSpawnScale();
            reset.Invoke(null, new object[] { npc.whoAmI });
            Check(((Array)stateField.GetValue(null)).GetValue(npc.whoAmI) == null,
                "NPC reuse drops shared persistent patch identities");
            Console.WriteLine("PASS: shared fire patches, broad clusters, varied size/timing, world-up flames on rotating anchors, three saved patterns and NPC reuse.");
        }
        finally
        {
            HookEndpointManager.Remove(push, recorder);
            nativeBody = oldBody;
            npc.frame = oldFrame;
            flameField.SetValue(null, oldFlame);
            reset.Invoke(null, new object[] { npc.whoAmI });
            statusSubmissions.Clear();
        }
    }

    private static void CheckIceGoreSpawnScale()
    {
        var ice = new global::SariaMod.Gores.IceGore2();
        var gore = new Gore { active = true, alpha = 255 };
        foreach (float scale in new[] { .22f, .48f, .95f, 2f })
        {
            gore.scale = scale; gore.numFrames = 0; gore.alpha = 255;
            ice.OnSpawn(gore, null);
            Check(gore.scale == scale && gore.timeLeft == 100, "small ice spawn preserves the supplied scale and initializes its lifetime");
            for (int i = 0; i < 50; i++) ice.Update(gore);
            Check(Math.Abs(gore.scale - scale * .5f) < .00001f,
                "small ice shrinks proportionally without a 2x reset, including reused gore slots");
        }
    }

    private static void CheckFrozenStateAndTransparency(Type visuals, object chilled, Rectangle frame, object mask)
    {
        MethodInfo create = visuals.GetMethods(All).Single(method => method.Name == "GetFrozenAttachments"
            && method.GetParameters().Length == 7);
        Type stateType = chilled.GetType();
        Array original = (Array)stateType.GetField("Attachments", All).GetValue(chilled);
        object frozen = create.Invoke(null, new object[] { chilled, frame, mask, new Vector2(1.4f, 0.8f),
            FrozenLargeArtwork, FrozenSmallArtwork, 13 });
        Array coverage = (Array)stateType.GetField("Attachments", All).GetValue(frozen);
        Check(!ReferenceEquals(frozen, chilled) && ReferenceEquals(original, stateType.GetField("Attachments", All).GetValue(chilled)),
            "frozen coverage owns a separate cached layout without changing the chilled pieces");
        Check(coverage.Length <= 256, "frozen layout stays bounded while pruning superseded or isolated pieces");
        FrozenPiece[] originalPieces = ReadFrozenAttachments(original), frozenPieces = ReadFrozenAttachments(coverage);
        foreach (FrozenPiece retained in frozenPieces.Where(piece => piece.Slot < 32))
            Check(originalPieces.Any(piece => piece.Same(retained)), "cached frozen state preserves every retained chilled chunk field");
        var getCached = Expression.Lambda<Func<object>>(Expression.Convert(Expression.Call(create,
            Expression.Constant(chilled, stateType), Expression.Constant(frame), Expression.Constant(mask, mask.GetType()),
            Expression.Constant(new Vector2(1.4f, 0.8f)), Expression.Constant(FrozenLargeArtwork, FrozenArtworkType),
            Expression.Constant(FrozenSmallArtwork, FrozenArtworkType), Expression.Constant(13)), typeof(object))).Compile();
        for (int i = 0; i < 100; i++) getCached();
        long before = GC.GetAllocatedBytesForCurrentThread();
        object lastCoverage = null;
        for (int i = 0; i < 10000; i++) lastCoverage = getCached();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(ReferenceEquals(lastCoverage, frozen) && allocated == 0,
            "warm frozen layout reuse allocates zero bytes and does not rebuild the coverage");

        var color = (Func<Color, float, float, Color>)visuals.GetMethod("GetNPCIceColor", All)
            .CreateDelegate(typeof(Func<Color, float, float, Color>));
        int previousAlpha = -1;
        for (int i = 0; i <= 100; i++)
        {
            Color value = color(Color.White, 1f, i / 100f);
            Check(value.A >= previousAlpha && value.A <= 174, "ice pulse opacity increases toward a translucent white peak");
            Check(value.R <= value.A && value.G <= value.A && value.B <= value.A,
                "ice draw color remains premultiplied, without an additive whitening layer");
            Check(color(Color.White, 0.5f, i / 100f).A <= value.A / 2 + 1, "fading chilled ice remains below the full pulse opacity");
            previousAlpha = value.A;
        }
        Check(color(Color.White, 0f, 1f) == Color.Transparent, "expired ice remains invisible at the white pulse peak");
        Console.WriteLine("PASS: cached frozen fill reuses its layout with zero warmed allocations; each ice sprite keeps its translucent pulse.");
    }

    private static void CheckFrozenNativeSpriteDraw(GameMain main, SpriteBatch batch, NPC npc,
        Texture2D bodyTexture, Vector2 screenPosition)
    {
        Type coatingType = Capture.Assembly.GetType("SariaMod.NpcFrozenBodyCoating", true);
        var reserveLayout = (Func<bool>)coatingType.GetMethod("TryReserveLayout", All).CreateDelegate(typeof(Func<bool>));
        var endFrame = (Action)coatingType.GetMethod("EndFrame", All).CreateDelegate(typeof(Action));
        endFrame();
        for (int i = 0; i < 4; i++) Check(reserveLayout(), "frame allows its bounded frozen layout preparation");
        Check(!reserveLayout(), "mass freeze defers excess dense layout work before allocating or scanning masks");
        endFrame();
        Check(reserveLayout(), "deferred frozen layouts can prepare on the next frame");
        endFrame();
        Type spritesType = Capture.Assembly.GetType("SariaMod.NpcFrozenBodySprites", true);
        Texture2D largeTexture = Fake<Texture2D>(), smallTexture = Fake<Texture2D>();
        Set(largeTexture, "<Width>k__BackingField", 48); Set(largeTexture, "<Height>k__BackingField", 36);
        Set(smallTexture, "<Width>k__BackingField", 16); Set(smallTexture, "<Height>k__BackingField", 20);
        Vector2 originalScale = new(1.4f, .8f);
        var oldBody = nativeBody;
        Rectangle oldFrame = npc.frame;
        try
        {
          foreach (int count in new[] { 14,27 })
          {
            var pieces = new FrozenPiece[count];
            for (int i = 0; i < count; i++)
                pieces[i] = new FrozenPiece(new Vector2(7.25f + i % 8 * 15, 9.75f + i / 8 * 24),
                    i % 2 == 0 ? .57f : .43f, i % 2 == 0, i < 3 ? i : 32 + i,
                    i >= 3, (i % 12) * MathHelper.TwoPi / 12, (SpriteEffects)(i % 4));
            FrozenPiece[] ordered = pieces.Reverse().Where(p => !p.Large)
                .Concat(pieces.Reverse().Where(p => p.Large)).ToArray();
            object sprites = spritesType.GetMethod("Create", All).Invoke(null,
                new object[] { FrozenAttachments(pieces),128,96,originalScale,13 });
            Check((int)spritesType.GetProperty("Count", All).GetValue(sprites) == count, "native cache retains every fitted chunk");
            var batchArg = Expression.Parameter(typeof(SpriteBatch));
            var dataArg = Expression.Parameter(typeof(object));
            var screenArg = Expression.Parameter(typeof(Vector2));
            var colorArg = Expression.Parameter(typeof(Color));
            var draw = Expression.Lambda<Action<SpriteBatch, object, Vector2, Color>>(Expression.Call(
                Expression.Constant(sprites, spritesType), spritesType.GetMethod("Draw", All), batchArg,
                Expression.Convert(dataArg, SpriteData), screenArg, Expression.Constant(largeTexture),
                Expression.Constant(smallTexture), colorArg), batchArg,dataArg,screenArg,colorArg).Compile();
            npc.frame = new Rectangle(0, 0, 128, 96);
            foreach (SpriteEffects effects in new[] { SpriteEffects.None, SpriteEffects.FlipHorizontally,
                SpriteEffects.FlipVertically, SpriteEffects.FlipHorizontally | SpriteEffects.FlipVertically })
            foreach (float rotation in new[] { 0f, 0.73f, -1.2f, MathF.PI })
            foreach (Vector2 scale in new[] { new Vector2(1.4f, 0.8f), new Vector2(-1.4f, 0.8f),
                new Vector2(2.1f, -0.4f), new Vector2(-0.7f, -1.2f) })
            {
                nativeBody = (_, b, n, _, s) =>
                {
                    b.Draw(bodyTexture, new Vector2(80, 120), n.frame, Color.White, rotation,
                        new Vector2(31, 73), scale, effects, 0f);
                    Submission body = last;
                    object captured = Snapshot(n);
                    statusSubmissions.Clear();
                    Color tint = new Color(130, 145, 160, 174);
                    draw(b, captured, s, tint);
                    Check(statusSubmissions.Count == count, "frozen chunks each submit their original native sprite");
                    int textureRuns = 0;
                    SpriteEffects bodyEffects = effects;
                    if (scale.X < 0) bodyEffects ^= SpriteEffects.FlipHorizontally;
                    if (scale.Y < 0) bodyEffects ^= SpriteEffects.FlipVertically;
                    bool mirrored = ((bodyEffects & SpriteEffects.FlipHorizontally) != 0)
                        != ((bodyEffects & SpriteEffects.FlipVertically) != 0);
                    float sizeMultiplier = Math.Min(Math.Abs(scale.X) / originalScale.X, Math.Abs(scale.Y) / originalScale.Y);
                    for (int i = 0; i < count; i++)
                    {
                        FrozenPiece piece = ordered[i];
                        Submission submitted = statusSubmissions[i];
                        Texture2D expectedTexture = piece.Large ? largeTexture : smallTexture;
                        Check(ReferenceEquals(submitted.Texture, expectedTexture) && submitted.Sx == 0 && submitted.Sy == 0
                            && submitted.Sw == 1 && submitted.Sh == 1, "native draw keeps the full original texture, without a flattened crop");
                        Check(submitted.Color == tint, "each native chunk receives its own unchanged translucent pulse");
                        Near(submitted.NativePoint(new Vector2(expectedTexture.Width,expectedTexture.Height) / 2, s),
                            body.NativePoint(piece.Position, s), "native chunk center stays on its captured rotated body anchor");
                        Check(Math.Abs(submitted.Dw - expectedTexture.Width * piece.Scale * sizeMultiplier) < .0001f
                            && Math.Abs(submitted.Dh - expectedTexture.Height * piece.Scale * sizeMultiplier) < .0001f,
                            "native chunk retains a uniform same-kind size after body scaling");
                        float localRotation = piece.Coherent ? piece.FrozenRotation : (((13 * 23 + piece.Slot * 37) % 7) - 3) * .14f;
                        float expectedRotation = MathF.Atan2(body.Sin,body.Cos) + (mirrored ? -localRotation : localRotation);
                        SpriteEffects localEffects = piece.Coherent ? piece.FrozenEffects
                            : (13 + piece.Slot) % 2 == 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
                        Check(Math.Abs(submitted.Sin - MathF.Sin(expectedRotation)) < .0001f
                            && Math.Abs(submitted.Cos - MathF.Cos(expectedRotation)) < .0001f
                            && submitted.Effects == (byte)(localEffects ^ bodyEffects),
                            "floating chunk rotation and captured body flips reach native SpriteBatch unchanged");
                        if (i == 0 || !ReferenceEquals(statusSubmissions[i - 1].Texture, submitted.Texture)) textureRuns++;
                    }
                    Check(textureRuns <= 2, "Small underlays and Large shell use only two contiguous texture runs");
                    if (effects != SpriteEffects.None || rotation != 0f || scale != new Vector2(1.4f, 0.8f)) return;
                    statusSubmissions.Clear();
                    collectStatusSubmissions = false;
                    for (int i = 0; i < 100; i++) draw(b, captured, s, tint);
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    int beforeSubmissions = submissions;
                    for (int i = 0; i < 10000; i++) draw(b, captured, s, tint);
                    Check(GC.GetAllocatedBytesForCurrentThread() - before == 0
                        && submissions - beforeSubmissions == count * 10000,
                        "ten thousand warm native draws allocate zero bytes and submit exactly one sprite per chunk");
                    collectStatusSubmissions = true;
                };
                invokeDraw(main, batch, npc, false, screenPosition);
            }
            Console.WriteLine("Frozen native sprites: pieces=" + count + ", transforms=64, warmDraws=10000, allocations=0.");
          }
            Console.WriteLine("PASS: native frozen textures keep floating rotation, full artwork, stable anchors, per-piece translucency and zero warmed allocations.");
        }
        finally
        {
            nativeBody = oldBody;
            npc.frame = oldFrame;
            collectStatusSubmissions = true;
            statusSubmissions.Clear();
        }
    }

    private static void CheckCanonicalStatusPatterns(NPC npc, Type visuals, Type maskType, MethodInfo getState)
    {
        Texture2D sheet = Fake<Texture2D>();
        Set(sheet, "<Width>k__BackingField", 32);
        Set(sheet, "<Height>k__BackingField", 32 * 33);
        Type keyType = visuals.GetNestedType("SpriteMaskKey", All);
        IDictionary masks = (IDictionary)visuals.GetField("AlphaMaskCache", All).GetValue(null);
        IDictionary templates = (IDictionary)visuals.GetField("SavedBodyPatterns", All).GetValue(null);
        object order = visuals.GetField("SavedBodyPatternOrder", All).GetValue(null);
        MethodInfo getPatterns = visuals.GetMethod("GetSavedBodyPatterns", All);
        MethodInfo reset = visuals.GetMethod("ResetNPCIceGoreVariants", All);
        object Key(int frame) => Activator.CreateInstance(keyType, All, null,
            new object[] { sheet, new Rectangle(0, frame * 32, 32, 32) }, null);
        object Mask(bool occupied, int offset)
        {
            byte[] pixels = new byte[32 * 32];
            var samples = new List<Vector2>();
            if (occupied)
                for (int y = offset; y < offset + 12; y++)
                    for (int x = offset; x < offset + 12; x++)
                    { pixels[x + y * 32] = 255; samples.Add(new Vector2(x, y)); }
            return Activator.CreateInstance(maskType, All, null,
                new object[] { true, pixels, 32, new Rectangle(offset, offset, 12, 12), samples }, null);
        }
        string Signature(Array layouts)
        {
            var points = new List<string>();
            foreach (object layout in layouts)
                foreach (object anchor in (Array)layout.GetType().GetField("anchors", All).GetValue(layout))
                    points.Add(anchor.GetType().GetField("Position", All).GetValue(anchor).ToString());
            return string.Join(";", points);
        }
        void ClearTemplates()
        {
            templates.Clear();
            order.GetType().GetMethod("Clear").Invoke(order, null);
        }
        object firstMask = Mask(true, 2), secondMask = Mask(true, 18), emptyMask = Mask(false, 0);
        var oldAsset = Terraria.GameContent.TextureAssets.Npc[npc.type];
        try
        {
            masks[Key(0)] = firstMask;
            masks[Key(1)] = secondMask;
            ClearTemplates();
            Array early = (Array)getPatterns.Invoke(null, new object[] { sheet, new Rectangle(0, 0, 32, 32), firstMask });
            ClearTemplates();
            Array late = (Array)getPatterns.Invoke(null, new object[] { sheet, new Rectangle(0, 32, 32, 32), secondMask });
            Check(Signature(early).Length > 0 && Signature(early) == Signature(late),
                "clients first seeing different animation frames save identical canonical patterns");

            for (int frame = 0; frame < 32; frame++) masks[Key(frame)] = emptyMask;
            masks[Key(32)] = secondMask;
            ClearTemplates();
            Rectangle lastFrame = new(0, 32 * 32, 32, 32);
            Array empty = (Array)getPatterns.Invoke(null, new object[] { sheet, lastFrame, secondMask });
            Check(Signature(empty).Length == 0,
                "canonical scan stops at32 and never substitutes the client's current later frame");
            Terraria.GameContent.TextureAssets.Npc[npc.type] = Asset(sheet);
            reset.Invoke(null, new object[] { npc.whoAmI });
            object state = getState.Invoke(null, new object[] { npc, lastFrame, secondMask, Vector2.One, 0 });
            Check(ReferenceEquals(state, getState.Invoke(null,
                new object[] { npc, lastFrame, secondMask, Vector2.One, 0 })),
                "an empty canonical template reuses its state rather than allocating every draw");
        }
        finally
        {
            Terraria.GameContent.TextureAssets.Npc[npc.type] = oldAsset;
            for (int frame = 0; frame <= 32; frame++) masks.Remove(Key(frame));
            ClearTemplates();
            reset.Invoke(null, new object[] { npc.whoAmI });
        }
    }

    private static void CheckSavedStatusPatterns(NPC npc, Texture2D texture, object mask, Rectangle frame,
        MethodInfo getState, object liveState)
    {
        Type visuals = Capture.Assembly.GetType("SariaMod.BurningBodyFlameVisuals", true);
        MethodInfo getPatterns = visuals.GetMethod("GetSavedBodyPatterns", All);
        IDictionary cache = (IDictionary)visuals.GetField("SavedBodyPatterns", All).GetValue(null);
        var order = visuals.GetField("SavedBodyPatternOrder", All).GetValue(null);
        Array patterns = (Array)getPatterns.Invoke(null, new object[] { texture, frame, mask });
        Check(patterns.Length == 3, "a body canvas saves exactly three shared pattern choices");
        Rectangle otherFrame = new(frame.X, frame.Y == 0 ? 96 : 0, frame.Width, frame.Height);
        Check(ReferenceEquals(patterns, getPatterns.Invoke(null, new object[] { texture, otherFrame, mask })),
            "animation frame offsets reuse the same saved patterns");
        int originalIndex = npc.whoAmI;
        try
        {
            var choices = new HashSet<int>();
            for (int index = 3; index < 6; index++)
            {
                npc.whoAmI = index;
                object state = getState.Invoke(null, new object[] { npc, frame, mask, new Vector2(1.4f, 0.8f), index - 3 });
                choices.Add((int)state.GetType().GetField("Pattern", All).GetValue(state));
                Check(ReferenceEquals(state, getState.Invoke(null, new object[] { npc, otherFrame, mask, new Vector2(1.4f, 0.8f), index - 3 })),
                    "each enemy retains its selected pattern across frames");
            }
            Check(choices.SetEquals(new[] { 0, 1, 2 }), "the synced choice selects each of the three saved patterns");
            // Removing a shared template must not invalidate an existing NPC's
            // copied attachment seeds or force it to choose another pattern.
            cache.Clear();
            order.GetType().GetMethod("Clear").Invoke(order, null);
            npc.whoAmI = originalIndex;
            Check(ReferenceEquals(liveState, getState.Invoke(null, new object[] { npc, otherFrame, mask, new Vector2(1.4f, 0.8f), 0 })),
                "saved-template eviction cannot reroll an active enemy's attachments");
        }
        finally
        {
            npc.whoAmI = originalIndex;
            for (int index = 3; index < 6; index++)
                visuals.GetMethod("ResetNPCIceGoreVariants", All).Invoke(null, new object[] { index });
        }
    }
}
