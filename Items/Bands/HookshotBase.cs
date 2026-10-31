using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Utilities;
using System;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Netcode.HookshotNetworking;
using SariaMod.Buffs;

namespace SariaMod.Items.Bands
{
/// <summary>
/// Shared configuration and constants for Hookshot, Longshot, and MaxShot
/// </summary>
public static class HookshotConfig
{
    // ===== DEBUG OPTIONS =====
    /// <summary>Set to true to show a red rectangle during the sweetspot window</summary>
    public const bool ShowSweetspotDebugRectangle = false;
    /// <summary>Set to true to log hook tile contact and snap resolution to debugsaria.txt</summary>
    public static bool EnableTileSnapDiagnostics = false;
    
    // ===== SHARED TIMING CONSTANTS =====
    /// <summary>Total frames before auto-pull triggers (or early release if debuffed)</summary>
    public const int EnemyHoldTime = 200;
    /// <summary>Sweetspot window start frame (170-188 = sweetspot)</summary>
    public const int SweetspotWindowStart = 160;
    /// <summary>Sweetspot window end frame (inclusive)</summary>
    public const int SweetspotWindowEnd = 184;
    /// <summary>Frame to play audio/visual cue for sweetspot timing</summary>
    public const int SweetspotCueFrame = 160;
    public const float CombatPullSpeed = 48f;
        
    /// <summary>Duration of dash cooldown debuff in frames (5 seconds = 300 frames)</summary>
    public const int DashCooldownDuration = 300;
    /// <summary>Cooldown for grapple-mode pierce immunity (2 seconds = 120 frames)</summary>
    public const int GrapplePierceImmunityCooldownDuration = 120;
    
    /// <summary>Maximum time for attack pull before auto-disconnect (8 seconds = 480 frames)</summary>
    public const int PullTimeoutFrames = 480;
        
    // ===== SHARED DISTANCES =====
    public const float HookshotRange = 960f;
    public const float LongshotRange = 1920f;
    public const float MaxShotRange = LongshotRange * 2.5f;
    public const float CameraStopPadding = 64f;
    public const float ArrivalDistance = 48f;
    public const float MinPullDistanceForSuccess = 48f;
    public const float HookDetectionRadius = 24f;
    public const float HookAttachDistance = 32f;
    // World-item pickup around the combat hook, shared by all variants and the server.
    public const float CombatItemPickupRadius = 20f;
    public const float LongRangeCompensationDistance = 200f * 16f;
    // Long-range shots already scale their retract speed with their range.
    // This additional bonus makes their return time shorter than the 200-block baseline.
    public const float LongRangeRetractSpeedBonus = 0.25f;
}
}
