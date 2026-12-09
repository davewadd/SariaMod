using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Ruby;
using GameMain = Terraria.Main;

internal static partial class RovaCoreVisualTests
{
    private static object OuterTransition(int age, object pose)
        => Animation.GetMethod("GetOuterRingTransition", All).Invoke(null, new object[] { age, pose });

    private static void CheckOuterRingTransition()
    {
        bool initialUnchanged = true, sameSizeEntrance = true, orderedExit = true, covered = true;
        for (int age = 0; age < 150; age++)
        {
            object pose = Pose(0, age);
            object transition = OuterTransition(age, pose);
            object outgoing = Field<object>(transition, "Outgoing");
            initialUnchanged &= Field<float>(outgoing, "Opacity") == Field<float>(pose, "Opacity")
                && Field<float>(outgoing, "Scale") == Field<float>(pose, "Scale")
                && Field<float>(outgoing, "Rotation") == Field<float>(pose, "Rotation")
                && Field<float>(Field<object>(transition, "Incoming"), "Opacity") == 0f;
        }
        for (int age = 150; age <= 1500; age++)
        {
            object pose = Pose(0, 400, false, age);
            object transition = OuterTransition(age, pose);
            object outgoing = Field<object>(transition, "Outgoing"), incoming = Field<object>(transition, "Incoming");
            float baseScale = Field<float>(pose, "Scale");
            float oldAlpha = Field<float>(outgoing, "Opacity"), newAlpha = Field<float>(incoming, "Opacity");
            sameSizeEntrance &= Field<float>(incoming, "Scale") == baseScale
                && Math.Abs(MathHelper.WrapAngle(Field<float>(incoming, "Rotation") - Field<float>(outgoing, "Rotation"))
                    - MathHelper.PiOver4) < 0.00001f;
            orderedExit &= (newAlpha == 1f || (oldAlpha == 1f && Field<float>(outgoing, "Scale") == baseScale))
                && Field<float>(outgoing, "Scale") <= baseScale * 1.121f;
            covered &= Math.Max(oldAlpha, newAlpha) == 1f;
        }
        Check(initialUnchanged, "layer 1 keeps its original inward formation before the repeating transition starts");
        Check(sameSizeEntrance, "each replacement fades in at the current ring's pulsing size, offset by 45 degrees");
        Check(orderedExit, "the old ring only expands and fades after its replacement reaches full opacity, with growth limited to 12 percent");
        Check(covered, "at least one layer 1 copy stays fully present throughout every transition");

        object halfway = OuterTransition(262, Pose(0, 400, false, 262));
        Check(Field<float>(Field<object>(halfway, "Outgoing"), "Opacity") > 0.5f
            && Field<float>(Field<object>(halfway, "Outgoing"), "Opacity") < 0.52f
            && Field<float>(Field<object>(halfway, "Incoming"), "Opacity") == 1f,
            "halfway through the exit, the old ring is half faded while its replacement remains solid");
        Check((int)Animation.GetField("OuterRingCycleTicks", All).GetRawConstantValue() == 150
            && (int)Animation.GetField("OuterRingFadeInTicks", All).GetRawConstantValue() == 75
            && (int)Animation.GetField("OuterRingFadeOutTicks", All).GetRawConstantValue() == 75,
            "layer 1 keeps its repeat interval and gives both fades 25 percent more time");
        object before = Field<object>(OuterTransition(299, Pose(0, 400, false, 299)), "Incoming");
        object after = Field<object>(OuterTransition(300, Pose(0, 400, false, 300)), "Outgoing");
        Check(Math.Abs(Field<float>(after, "Rotation") - Field<float>(before, "Rotation") - 0.006f) < 0.00001f
            && Field<float>(after, "Scale") == Value(0, 300, "Scale", false)
            && Field<float>(after, "Opacity") == 1f,
            "the replacement becomes the next current ring without a rotation, size or opacity reset");
        CheckActiveCoreVisuals();
    }

    private static void CheckActiveCoreVisuals()
    {
        var growing = Animation.GetMethod("GetGrowingOuterRingTransition", All);
        float activeGrowth = (float)Animation.GetField("ActiveOuterRingExitGrowth", All).GetRawConstantValue();
        object pose = Pose(0, 400, false, 299);
        float baseScale = Field<float>(pose, "Scale");
        float Exit(float growth) => Field<float>(Field<object>(growing.Invoke(null, new object[] { 298, pose, growth }), "Outgoing"), "Scale");
        Check(Exit(0.12f) == Field<float>(Field<object>(OuterTransition(298, pose), "Outgoing"), "Scale")
            && Exit(activeGrowth) > baseScale * 1.3f && Exit(activeGrowth) <= baseScale * (1f + activeGrowth) + 0.0001f,
            "while active, each outgoing back-ring copy spreads farther than the resting twelve percent");

        var center = Center(7); center.Projectile.whoAmI = 5; GameMain.projectile[5] = center.Projectile;
        center.Projectile.Center = new Vector2(900);
        var states = (IDictionary)Visual.GetField("States", All).GetValue(null);
        Type Smoke = Visual.Assembly.GetType("SariaMod.Items.Ruby.EruptionSmokeVisuals", true);
        IList Puffs(string name = "Smoke") => (IList)Field<object>(Field<object>(states[5], name), "smokePuffs");
        try
        {
            for (int i = 0; i < 90; i++) Update(center.Projectile);
            Check(Field<float>(states[5], "Activity") == 0f && Field<float>(states[5], "RingBoost") == 0f
                && Puffs().Count == 0 && Puffs("RingSmoke").Count == 0,
                "a charging core keeps its resting ring timing and puts out no smoke");
            Set(center, "BeamFired", true); Set(center, "BeamCooldownTimer", 0);
            for (int i = 0; i < 90; i++) Update(center.Projectile);
            float boost = Field<float>(states[5], "RingBoost");
            Check(Math.Abs(Field<float>(states[5], "Activity") - 1f) < 0.0001f && boost > 70f && boost < 90f,
                "a firing core eases in, then runs its back ring at twice the resting rate");
            var ring = Puffs("RingSmoke").Cast<object>().ToArray();
            Check(ring.Length > 12 && ring.Length <= 48 && Puffs().Count == 0
                && ring.All(p => Field<bool>(p, "Cooling")
                    && Vector2.Dot(Field<Vector2>(p, "Velocity"), Field<Vector2>(p, "Position") - center.Projectile.Center) > 0f),
                "the firing core sends out small heated smoke rings, and no vent smoke yet");
            var ages = ring.Select(p => Field<int>(p, "Alpha")).ToArray();
            Check(ages.Distinct().Count() > 1 && ring.All(p => (int)Field<object>(p, "Kind")
                    == (int)(float)Smoke.GetMethod("GetCoolingStage", All).Invoke(null, new object[] { Field<int>(p, "Alpha") })),
                "each ring puff tracks its own cooling color as it ages");
            float Stage(int alpha) => (float)Smoke.GetMethod("GetCoolingStage", All).Invoke(null, new object[] { alpha });
            Check(Stage(0) == 0f && Math.Abs(Stage(64) - 1f) < 0.01f && Math.Abs(Stage(128) - 2f) < 0.01f
                && Stage(192) == 3f && Stage(255) == 3f,
                "ring smoke cools from yellow through yellow orange and red to smoke by three quarters of its life");
            int cooldownEnd = (int)typeof(RovaCenter).GetField("NextChargeDelayTicks", All).GetRawConstantValue();
            Set(center, "BeamCooldownTimer", cooldownEnd / 2);
            int ringAtRest = Puffs("RingSmoke").Count;
            for (int i = 0; i < 60; i++) Update(center.Projectile);
            float cooling = Field<float>(states[5], "Activity");
            var vent = Puffs().Cast<object>().Select(p => Field<Vector2>(p, "Velocity")).ToArray();
            Check(Math.Abs(cooling - 0.5f) < 0.0001f && vent.Length > 0 && Puffs("RingSmoke").Count < ringAtRest
                && vent.All(v => v.Y < 0f && Math.Abs(v.X) <= 0.35f && Math.Abs(v.X) < -v.Y),
                "halfway through cooling, the ring stops and a thinner vent smoke rises out of the center");
            Set(center, "BeamCooldownTimer", cooldownEnd);
            for (int i = 0; i < 200; i++) Update(center.Projectile);
            Check(Field<float>(states[5], "Activity") == 0f && Puffs().Count == 0 && Puffs("RingSmoke").Count == 0,
                "once cooling ends, a Rova still waiting for a target stops venting and its back ring returns to resting");
            Set(center, "BeamFired", false);
            for (int i = 0; i < 200; i++) Update(center.Projectile);
            Check(Field<float>(states[5], "Activity") == 0f && Puffs().Count == 0 && Puffs("RingSmoke").Count == 0,
                "the next charge settles back to the resting core and its smoke fades away");
        }
        finally { Visual.GetMethod("Remove", All).Invoke(null, new object[] { 5 }); center.Projectile.active = false; }
    }

    private static void CheckOuterRingRendering(GraphicsDevice device, SpriteBatch batch, RovaCenter center,
        Asset<Texture2D>[] assets, IDictionary states, MethodInfo draw)
    {
        using var empty = new Texture2D(device, 1, 1);
        empty.SetData(new[] { Color.Transparent });
        var saved = assets.ToArray();
        var edges = (Texture2D[])Visual.GetField("SoftenedLayers", All).GetValue(null);
        var savedEdge = edges[1];
        for (int i = 1; i < assets.Length; i++) assets[i] = Asset(empty);
        edges[1] = empty;
        ResetFlames();
        Set(center, "BeamFired", true); Set(center, "BeamCooldownTimer", 0); Set(center, "StateTimer", 400);
        Set(states[0], "BeamFadeStartAge", -1);
        // These frames check the resting ring timeline, without the firing boost.
        Set(states[0], "RingBoost", 0f); Set(states[0], "Activity", 0f);
        Type warp = typeof(RovaCenter).Assembly.GetType("SariaMod.Items.Ruby.RovaCoreLayerWarp", true);
        using var target = new RenderTarget2D(device, 240, 240, false, SurfaceFormat.Color, DepthFormat.None);
        Color[] Frame(int age, object singlePose = null)
        {
            Set(states[0], "Age", age);
            device.SetRenderTarget(target); device.Clear(Color.Transparent);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            if (singlePose == null)
                draw.Invoke(null, new object[] { center.Projectile, new Vector2(120), null });
            else
            {
                object backdrop = Animation.GetMethod("GetOuterRingBackdrop", All).Invoke(null,
                    new[] { Pose(0, 400, false, age) });
                warp.GetMethod("Draw", All).Invoke(null, new object[] { batch, edges[0], new Vector2(120), backdrop, age, 0 });
                warp.GetMethod("Draw", All).Invoke(null, new object[] { batch, edges[0], new Vector2(120), singlePose, age, 0 });
            }
            batch.End(); device.SetRenderTarget(null);
            var pixels = new Color[240 * 240]; target.GetData(pixels); return pixels;
        }
        var overlapping = Frame(180);
        var oldOnly = Frame(180, Pose(0, 400, false, 180));
        int changed = overlapping.Zip(oldOnly).Count(p => p.First != p.Second);
        Check(changed > 500, $"GPU rendering includes the partially faded-in replacement ({changed} changed pixels)");
        object incoming = Field<object>(OuterTransition(299, Pose(0, 400, false, 299)), "Incoming");
        Check(Frame(299).SequenceEqual(Frame(299, incoming)),
            "after the outward fade, GPU rendering contains the replacement over its faint larger backdrop, with no old-ring ghost");

        var frames = new List<Texture2D>();
        try
        {
            foreach (int age in new[] { 150, 188, 225, 262, 299, 300 })
            {
                var texture = new Texture2D(device, 240, 240);
                texture.SetData(Frame(age)); frames.Add(texture);
            }
            using var sheet = new RenderTarget2D(device, 960, 640, false, SurfaceFormat.Color, DepthFormat.None);
            device.SetRenderTarget(sheet); device.Clear(new Color(24, 28, 35));
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            for (int i = 0; i < frames.Count; i++)
                batch.Draw(frames[i], new Rectangle(i % 3 * 320, i / 3 * 320, 320, 320), Color.White);
            batch.End(); device.SetRenderTarget(null);
            using var png = File.Create("Performance/Temporary/Reports/RovaLayeredCore/OuterRingTransitionStages.png");
            sheet.SaveAsPng(png, 960, 640);
        }
        finally
        {
            foreach (var texture in frames) texture.Dispose();
            for (int i = 0; i < assets.Length; i++) assets[i] = saved[i];
            edges[1] = savedEdge;
            ResetFlames();
        }
    }
}
