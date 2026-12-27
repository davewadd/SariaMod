using System;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.UI;
using Terraria;
using Terraria.Graphics;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static int formWheelShots;

    // Stands in for the game's shot code: it turns the player left, towards the click.
    private static void FormWheelShoot(Player player, int i, Item item, int damage)
    {
        formWheelShots++;
        FormWheelTurn(player, -1);
    }

    private static void FormWheelSetDirection(Player player, int dir) => player.direction = dir;

    private static void FormWheelTurn(Player player, int dir)
    {
        MethodInfo hook = typeof(HealBall).GetMethod("ChangeDirUnlessSariaOut", All);
        hook.Invoke(null, new object[] { Delegate.CreateDelegate(hook.GetParameters()[0].ParameterType,
            typeof(SariaLinkCableRuntimeTests).GetMethod(nameof(FormWheelSetDirection), All)), player, dir });
    }

    private static void CheckFormChangeWheel()
    {
        Type wheel = typeof(SariaFormChangeUISystem);
        var offsets = (Vector2[])wheel.GetField("SlotOffsets", All).GetValue(null);
        MethodInfo getScale = wheel.GetMethod("GetWheelScale", All);
        MethodInfo findSlot = wheel.GetMethod("FindHoveredSlot", All);
        const float orbRadius = 15f * 1.25f;

        SpriteViewMatrix oldView = GameMain.GameViewMatrix;
        int oldWidth = GameMain.screenWidth, oldHeight = GameMain.screenHeight;
        int oldMouseX = GameMain.mouseX, oldMouseY = GameMain.mouseY;
        Vector2 oldScreen = GameMain.screenPosition;
        try
        {
            Near((float)getScale.Invoke(null, new object[] { 1920, 1009, 1.88f }), 1.15f,
                "the wheel is unchanged at 188% zoom in a 1920x1009 window");

            NewOwner();
            GameMain.screenPosition = Vector2.Zero;
            GameMain.GameViewMatrix = (SpriteViewMatrix)FormatterServices.GetUninitializedObject(typeof(SpriteViewMatrix));
            foreach (var (width, height) in new[] { (800, 600), (1280, 1024), (1366, 768), (1920, 1009), (1920, 1080),
                (2560, 1080), (3440, 1440), (3840, 2160), (1080, 1920) })
            foreach (float zoom in new[] { 1f, 1.5f, 1.88f, 2f, 4f })
            {
                GameMain.screenWidth = width;
                GameMain.screenHeight = height;
                GameMain.GameViewMatrix.Zoom = new Vector2(zoom);
                float pixels = (float)getScale.Invoke(null, new object[] { width, height, zoom }) * zoom;
                float shorter = Math.Min(width, height);
                string where = $"{width}x{height} at zoom {zoom}";
                Check(Math.Abs(pixels * 2f * (175f + orbRadius) / shorter - 0.83f) < 0.005f,
                    $"the wheel fills 83% of the shorter side, {where}");
                for (int slot = 0; slot < offsets.Length; slot++)
                {
                    Vector2 drawn = new Vector2(width, height) / 2f + (offsets[slot] + new Vector2(1.5f, 0f)) * pixels;
                    float radius = orbRadius * pixels;
                    Check(drawn.X - radius >= 0f && drawn.Y - radius >= 0f
                        && drawn.X + radius <= width && drawn.Y + radius <= height,
                        $"orb {slot} is fully on screen, {where}");
                    // Points just inside and outside the drawn orb, as the world zoomed mouse.
                    foreach (var (reach, expected) in new[] { (0f, slot), (0.9f, slot), (1.1f, -1) })
                    {
                        Vector2 screen = drawn + new Vector2(0f, radius * reach);
                        Vector2 world = (screen - new Vector2(width, height) / 2f) / zoom + new Vector2(width, height) / 2f;
                        GameMain.mouseX = (int)Math.Round(world.X);
                        GameMain.mouseY = (int)Math.Round(world.Y);
                        Check((int)findSlot.Invoke(null, null) == expected,
                            $"clicking matches the drawn orb {slot} at {reach} of its radius, {where}");
                    }
                }
            }

            GameMain.netMode = NetmodeID.SinglePlayer;
            GameMain.myPlayer = 0;
            foreach (Projectile projectile in GameMain.projectile) projectile.active = false;
            Player player = NewOwner().Player;
            Saria saria = NewSaria();
            GameMain.projectile[0] = saria.Projectile;
            MethodInfo shoot = typeof(HealBall).GetMethod("ShootWithoutTurning", All);
            Delegate original = Delegate.CreateDelegate(shoot.GetParameters()[0].ParameterType,
                typeof(SariaLinkCableRuntimeTests).GetMethod(nameof(FormWheelShoot), All));
            int Shoot(int changeForm, bool healBall, int altFunction = 0)
            {
                var item = new Item { type = ItemID.Wood };
                if (healBall)
                    typeof(Item).GetProperty("ModItem", All).SetValue(item, new HealBall());
                saria.ChangeForm = changeForm;
                player.altFunctionUse = altFunction;
                player.direction = 1;
                formWheelShots = 0;
                shoot.Invoke(null, new object[] { original, player, 0, item, 1 });
                Check(formWheelShots == 1, "the item use itself always runs");
                return player.direction;
            }
            Check(Shoot(1, true) == 1, "a click on the open wheel does not turn the player");
            Check(Shoot(0, true) == 1, "using the Heal Ball with Saria out does not turn the player");
            Check(Shoot(0, true, 2) == 1, "right clicking with Saria out does not turn the player");
            FormWheelTurn(player, -1);
            Check(player.direction == -1, "the player can still turn normally between uses");
            Check(Shoot(0, false) == -1, "another item still turns the player with Saria out");
            saria.Projectile.active = false;
            Check(Shoot(0, true) == -1, "throwing the ball to summon Saria still turns the player");
        }
        finally
        {
            GameMain.GameViewMatrix = oldView;
            GameMain.screenWidth = oldWidth;
            GameMain.screenHeight = oldHeight;
            GameMain.mouseX = oldMouseX;
            GameMain.mouseY = oldMouseY;
            GameMain.screenPosition = oldScreen;
            foreach (Projectile projectile in GameMain.projectile) projectile.active = false;
        }
    }
}
