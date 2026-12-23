using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameInput;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.UI;
using SariaMod.Items.zTalking;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Debug UI panel that shows Saria's internal state values.
    /// Single scrollable panel — mouse-wheel or drag the scrollbar to scroll.
    /// Panel open state persists via FairyPlayer.DebugPanelOpen.
    /// </summary>
    public class SariaDebugUIPanel : UIState
    {

        // ── Upgrade toggle labels (indices 1–24, fixed mapping) ──────────────────
        private static readonly (int Index, string Label)[] UpgradeLabels =
        {
            (1,  "Base Upg 1"),   (2,  "Base Upg 2"),   (3,  "Base Upg 3"),
            (4,  "Psychic Upg 1"), (5,  "Psychic Upg 2"), (6,  "Psychic Upg 3"),
            (7,  "Water Upg 1"),   (8,  "Water Upg 2"),   (9,  "Water Upg 3"),
            (10, "Fire Upg 1"),    (11, "Fire Upg 2"),    (12, "Fire Upg 3"),
            (13, "Elec Upg 1"),    (14, "Elec Upg 2"),    (15, "Elec Upg 3"),
            (16, "Rock Upg 1"),    (17, "Rock Upg 2"),    (18, "Rock Upg 3"),
            (19, "Bug Upg 1"),     (20, "Bug Upg 2"),     (21, "Bug Upg 3"),
            (22, "Ghost Upg 1"),   (23, "Ghost Upg 2"),   (24, "Ghost Upg 3"),
        };

        // Add an index here when its upgrade gains a real gameplay function.
        private static readonly HashSet<int> ImplementedUpgradeIndices = new HashSet<int>
        {
            4,  // Psychic upgrade 1: additional Psychic Field.
            5,  // Psychic upgrade 2: five pellets per psychic hit.
            6,  // Psychic upgrade 3: collateral hits around the victim.
            7,  // Water upgrade 1: Ice Burst freezes non-boss enemies.
            9,  // Water upgrade 3: full-reserve healing bubbles seek enemies.
            10, // Fire upgrade 1: clustered eruption.
            11, // Fire upgrade 2: persistent Rova sentry.
            13, // Electric upgrade 1: a small bolt through the enemies she touches.
        };
        // ── Toggle / eye button constants ─────────────────────────────────────────
        private const int ButtonWidth        = 80;
        private const int ButtonHeight       = 26;
        private const int ButtonMarginLeft   = 16;
        private const int ButtonMarginBottom = 50;
        private const int EyeButtonWidth      = 40;
        private const int EyeButtonMarginLeft = 16 + 80 + 6;

        // ── Panel geometry ────────────────────────────────────────────────────────
        private const int PanelWidth        = 260;
        private const int PanelHeight       = 696;  // capped visible height
        private const int PanelMarginLeft   = 16;
        private const int PanelMarginBottom = 84;
        private const int SelectorTopOffset = 28;
        private const int SelectorHeight    = 26;
        private const int SelectorArrowWidth = 30;
        private const int SelectorSidePad   = 8;
        private const int SelectorGap       = 4;
        private const int ContentStartY     = 64;   // below title and Saria selector

        // Measured content height (FirstRowY=4 + all rows/seps/padding):
        //   16 stat rows×26 + dist row(30) + sep(9) + 6 probe rows×26 + det-right(30)
        //   + sep(9) + label(26)
        //   + 13 biome rows×26 + meteor(28) + sep(9) + 7 depth rows×26 + rain(28)
        //   + sep(9) + 8 environment rows×26 + bottom pad(12) = ~1385
        //   Round up so MaxScroll = ContentTotalH - VisibleH is always enough.
        //   +52 for the two region trackers (Near Player / Near Saria).
        //   +52 for the two deep spawn-cap diagnostic rows (Global NPCs / Fed(P/S)).
        private const int ContentTotalH = 3900;

        // ── Row layout ────────────────────────────────────────────────────────────
        private const int RowHeight = 26;
        private const int LabelX    = 12;
        private const int ValueX    = 170;
        private const int FirstRowY = 4;

        // ── Scrollbar ─────────────────────────────────────────────────────────────
        private const int ScrollBarWidth = 8;
        private const int ScrollBarPad   = 2;
        private static readonly Color ScrollTrackColor = new Color(20, 20, 25, 180);
        private static readonly Color ScrollThumbColor = new Color(100, 110, 130, 220);
        private static readonly Color ScrollThumbHover = new Color(140, 160, 200, 240);

        private float _scrollY             = 0f;
        private bool  _scrollDragging      = false;
        private float _scrollDragStartY    = 0f;
        private float _scrollDragStartVal  = 0f;
        private bool  _editingSariaXp      = false;
        private string _sariaXpText        = string.Empty;
        private bool  _sariaXpSelectAll    = false;
        private bool  _sariaXpMouseDown   = false;
        private Rectangle _sariaXpInputBox = Rectangle.Empty;
        private Rectangle _contentViewport = Rectangle.Empty;
        private int _selectedSariaOwner = -1;
        private int _selectedSariaIdentity = -1;
        private Saria _selectedSariaInstance;
        private bool _selectionWasManuallyChanged;

        private sealed class TmUnlockEntry
        {
            public string Name;
            public Func<FairyPlayer, bool> GetForm;
            public Action<FairyPlayer, bool> SetForm;
            public Func<FairyPlayer, bool> GetCharge;
            public Action<FairyPlayer, bool> SetCharge;
            public bool FormLocked;
        }

        private static readonly TmUnlockEntry[] TmUnlockEntries =
        {
            new TmUnlockEntry
            {
                Name = "Psychic",
                GetForm = _ => true,
                SetForm = (_, _) => { },
                GetCharge = fp => fp.SariaUnlockPsychic2,
                SetCharge = (fp, value) => fp.SariaUnlockPsychic2 = value,
                FormLocked = true,
            },
            new TmUnlockEntry
            {
                Name = "Water",
                GetForm = fp => fp.SariaUnlockWater,
                SetForm = (fp, value) => fp.SariaUnlockWater = value,
                GetCharge = fp => fp.SariaUnlockWater2,
                SetCharge = (fp, value) => fp.SariaUnlockWater2 = value,
            },
            new TmUnlockEntry
            {
                Name = "Fire",
                GetForm = fp => fp.SariaUnlockFire,
                SetForm = (fp, value) => fp.SariaUnlockFire = value,
                GetCharge = fp => fp.SariaUnlockFire2,
                SetCharge = (fp, value) => fp.SariaUnlockFire2 = value,
            },
            new TmUnlockEntry
            {
                Name = "Electric",
                GetForm = fp => fp.SariaUnlockElectric,
                SetForm = (fp, value) => fp.SariaUnlockElectric = value,
                GetCharge = fp => fp.SariaUnlockElectric2,
                SetCharge = (fp, value) => fp.SariaUnlockElectric2 = value,
            },
            new TmUnlockEntry
            {
                Name = "Rock",
                GetForm = fp => fp.SariaUnlockRock,
                SetForm = (fp, value) => fp.SariaUnlockRock = value,
                GetCharge = fp => fp.SariaUnlockRock2,
                SetCharge = (fp, value) => fp.SariaUnlockRock2 = value,
            },
            new TmUnlockEntry
            {
                Name = "Bug",
                GetForm = fp => fp.SariaUnlockBug,
                SetForm = (fp, value) => fp.SariaUnlockBug = value,
                GetCharge = fp => fp.SariaUnlockBug2,
                SetCharge = (fp, value) => fp.SariaUnlockBug2 = value,
            },
            new TmUnlockEntry
            {
                Name = "Ghost",
                GetForm = fp => fp.SariaUnlockGhost,
                SetForm = (fp, value) => fp.SariaUnlockGhost = value,
                GetCharge = fp => fp.SariaUnlockGhost2,
                SetCharge = (fp, value) => fp.SariaUnlockGhost2 = value,
            },
        };

        // ── Colors ────────────────────────────────────────────────────────────────
        private static readonly Color PanelBg             = new Color(30, 30, 35, 220);
        private static readonly Color PanelBorder         = new Color(70, 70, 80, 255);
        private static readonly Color ButtonBg            = new Color(50, 50, 58, 230);
        private static readonly Color ButtonBgHover       = new Color(70, 70, 82, 240);
        private static readonly Color ButtonText          = new Color(200, 200, 200);
        private static readonly Color SelectorGreen       = new Color(80, 220, 100);
        private static readonly Color SelectorGreenHover  = new Color(130, 255, 150);
        private static readonly Color SelectorGreenMuted  = new Color(45, 100, 55);
        private static readonly Color SelectorSlotBg      = new Color(24, 46, 30, 235);
        private static readonly Color FrameColor          = new Color(120, 200, 255);
        private static readonly Color EatingColor         = new Color(255, 200, 100);
        private static readonly Color SleepColor          = new Color(160, 130, 255);
        private static readonly Color CanMoveColor        = new Color(100, 255, 140);
        private static readonly Color SneezeColor         = new Color(255, 140, 140);
        private static readonly Color MoveTimerColor      = new Color(200, 220, 130);
        private static readonly Color MoodColor           = new Color(255, 180, 220);
        private static readonly Color ChannelTimeColor    = new Color(255, 160, 80);
        private static readonly Color ChannelStateColor   = new Color(80, 200, 255);
        private static readonly Color IsChargingColor     = new Color(255, 220, 60);
        private static readonly Color BloodSneezeColor    = new Color(200, 60, 60);
        private static readonly Color SneezeBiomeRateColor= new Color(255, 100, 100);
        private static readonly Color CantAttackColor     = new Color(255, 120, 160);
        private static readonly Color SicknessBarColor    = new Color(100, 220, 180);
        private static readonly Color PeriodTimerColor    = new Color(180, 140, 255);
        private static readonly Color DecayChangeColor    = new Color(255, 200, 80);
        private static readonly Color ValueColor          = new Color(240, 240, 240);
        private static readonly Color ProbeActiveColor    = new Color(100, 255, 140);
        private static readonly Color ProbeInactiveColor  = new Color(180, 180, 180);
        private static readonly Color ProbeWallColor      = new Color(255, 160, 80);
        private static readonly Color FollowColor         = new Color(180, 80, 255);
        private static readonly Color CursedColor         = new Color(140, 60, 200);
        private static Color DialogueActiveColor   => SariaText.ForesightMint;
        private static Color DialogueInactiveColor => SariaText.StalfosGrey;
        private static Color DialogueTimerColor    => SariaText.ZoraBlue;
        private static Color DialogueSelectorColor => SariaText.RupeeViolet;

        // ── SariaText palette aliases ─────────────────────────────────────────────
        private static Color ST_KokiriGreen    => SariaText.KokiriGreen;
        private static Color ST_ZoraBlue       => SariaText.ZoraBlue;
        private static Color ST_GerudoOrange   => SariaText.GerudoOrange;
        private static Color ST_ThunderGold    => SariaText.ThunderGold;
        private static Color ST_RupeeViolet    => SariaText.RupeeViolet;
        private static Color ST_LurantisPink   => SariaText.LurantisPink;
        private static Color ST_PoeLavender    => SariaText.PoeLavender;
        private static Color ST_ForesightMint  => SariaText.ForesightMint;
        private static Color ST_InfoCyan       => SariaText.InfoCyan;
        private static Color ST_PureWhite      => SariaText.PureWhite;
        private static Color ST_StalfosGrey    => SariaText.StalfosGrey;
        private static Color ST_SkullkidRed    => SariaText.SkullkidRed;

        // ── Helpers ───────────────────────────────────────────────────────────────
        private int   PanelTop  => Main.screenHeight - PanelMarginBottom - PanelHeight;
        private int   VisibleH  => PanelHeight - ContentStartY;
        private float MaxScroll => Math.Max(0f, ContentTotalH - VisibleH);

        private void ApplyScrollWheel(int wheel)
        {
            if (wheel == 0 || !PanelOpen)
                return;

            _scrollY = Math.Clamp(_scrollY - Math.Sign(wheel) * RowHeight * 3, 0, MaxScroll);
        }

        private bool PanelOpen
        {
            get => Main.LocalPlayer.GetModPlayer<FairyPlayer>().DebugPanelOpen;
            set => Main.LocalPlayer.GetModPlayer<FairyPlayer>().DebugPanelOpen = value;
        }

        public void ResetSelection()
        {
            SelectNone();
            _selectionWasManuallyChanged = false;
            _scrollY = 0f;
            _scrollDragging = false;
            _editingSariaXp = false;
            _sariaXpInputBox = Rectangle.Empty;
        }

        private void SelectNone()
        {
            _selectedSariaOwner = -1;
            _selectedSariaIdentity = -1;
            _selectedSariaInstance = null;
            _editingSariaXp = false;
            _sariaXpSelectAll = false;
            _sariaXpInputBox = Rectangle.Empty;
            _contentViewport = Rectangle.Empty;
            _scrollDragging = false;
        }

        private static List<Projectile> GetActiveSarias()
        {
            int sariaType = ModContent.ProjectileType<Saria>();
            List<Projectile> activeSarias = new List<Projectile>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.type == sariaType
                    && projectile.owner >= 0
                    && projectile.owner < Main.maxPlayers
                    && Main.player[projectile.owner].active
                    && projectile.ModProjectile is Saria)
                {
                    activeSarias.Add(projectile);
                }
            }

            // The first click to the right of None reaches the local player's
            // Saria first, followed by the remaining active Sarias in a stable
            // owner/identity order.
            activeSarias.Sort((left, right) =>
            {
                bool leftIsLocal = left.owner == Main.myPlayer;
                bool rightIsLocal = right.owner == Main.myPlayer;
                if (leftIsLocal != rightIsLocal)
                    return leftIsLocal ? -1 : 1;

                int ownerComparison = left.owner.CompareTo(right.owner);
                if (ownerComparison != 0)
                    return ownerComparison;

                int identityComparison = left.identity.CompareTo(right.identity);
                return identityComparison != 0
                    ? identityComparison
                    : left.whoAmI.CompareTo(right.whoAmI);
            });

            return activeSarias;
        }

        private void SelectSaria(Projectile projectile)
        {
            _selectedSariaOwner = projectile.owner;
            _selectedSariaIdentity = projectile.identity;
            _selectedSariaInstance = projectile.ModProjectile as Saria;
        }

        private Saria ResolveSelectedSaria(List<Projectile> activeSarias)
        {
            if (_selectedSariaOwner < 0 || _selectedSariaIdentity < 0)
                return null;

            for (int i = 0; i < activeSarias.Count; i++)
            {
                Projectile projectile = activeSarias[i];
                if (projectile.owner == _selectedSariaOwner
                    && projectile.identity == _selectedSariaIdentity
                    && projectile.ModProjectile is Saria saria
                    && ReferenceEquals(saria, _selectedSariaInstance))
                {
                    return saria;
                }
            }

            // A despawned or replaced projectile must never silently retarget
            // the panel to a different Saria.
            SelectNone();
            return null;
        }

        private Saria ResolveSelectedOrLocalDefault(List<Projectile> activeSarias)
        {
            Saria selectedSaria = ResolveSelectedSaria(activeSarias);
            if (selectedSaria != null || _selectionWasManuallyChanged)
                return selectedSaria;

            // Each client initially watches its own Saria. Keep None when this
            // player has no Saria yet, and continue waiting for owner sync or a
            // later summon unless the player deliberately cycles the selector.
            for (int i = 0; i < activeSarias.Count; i++)
            {
                Projectile projectile = activeSarias[i];
                if (projectile.owner != Main.myPlayer)
                    continue;

                SelectSaria(projectile);
                return projectile.ModProjectile as Saria;
            }

            return null;
        }

        private void CycleSelectedSaria(int direction, List<Projectile> activeSarias)
        {
            int currentSlot = 0; // slot zero is always None
            for (int i = 0; i < activeSarias.Count; i++)
            {
                Projectile projectile = activeSarias[i];
                if (projectile.owner == _selectedSariaOwner
                    && projectile.identity == _selectedSariaIdentity
                    && ReferenceEquals(projectile.ModProjectile, _selectedSariaInstance))
                {
                    currentSlot = i + 1;
                    break;
                }
            }

            int slotCount = activeSarias.Count + 1;
            int nextSlot = (currentSlot + direction) % slotCount;
            if (nextSlot < 0)
                nextSlot += slotCount;

            if (nextSlot == 0)
            {
                SelectNone();
            }
            else
            {
                SelectSaria(activeSarias[nextSlot - 1]);
            }

            _selectionWasManuallyChanged = true;
            _editingSariaXp = false;
            _sariaXpSelectAll = false;
            _sariaXpInputBox = Rectangle.Empty;
            _scrollDragging = false;
        }

        // ═════════════════════════════════════════════════════════════════════════
        public override void Draw(SpriteBatch spriteBatch)
        {
            if (!SariaDebugUISystem.DebugEnabled)
                return;

            if (Main.keyState.IsKeyDown(Keys.X) && !Main.oldKeyState.IsKeyDown(Keys.X))
            {
                PanelOpen = !PanelOpen;
                if (!PanelOpen)
                    CancelSariaXpEditing();
            }

            DrawEyeButton(spriteBatch);
            DrawToggleButton(spriteBatch);

            if (!PanelOpen)
                return;

            int panelX = PanelMarginLeft;
            int panelY = PanelTop;
            Rectangle panelRect = new Rectangle(panelX, panelY, PanelWidth, PanelHeight);

            // ── Mouse-wheel scroll ────────────────────────────────────────────────
            if (panelRect.Contains(Main.mouseX, Main.mouseY))
            {
                PlayerInput.LockVanillaMouseScroll("SariaMod/SariaDebugPanel");
                int wheel = PlayerInput.ScrollWheelDelta;
                if (wheel != 0)
                    ApplyScrollWheel(wheel);
                Main.LocalPlayer.mouseInterface = true;
            }

            DrawPanel(spriteBatch, GetActiveSarias());
        }

        public override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            bool xpMousePressed = Main.mouseLeft && !_sariaXpMouseDown;
            _sariaXpMouseDown = Main.mouseLeft;

            if (!PanelOpen)
            {
                CancelSariaXpEditing();
                return;
            }

            // Validate the selected projectile before the previous frame's XP
            // input bounds can commit or consume anything. A despawn or player
            // departure therefore cancels editing and resolves to None first.
            if (ResolveSelectedOrLocalDefault(GetActiveSarias()) == null)
            {
                CancelSariaXpEditing();
                return;
            }

            GetSelectorRectangles(
                PanelMarginLeft,
                PanelTop,
                out Rectangle leftSelectorArrow,
                out Rectangle rightSelectorArrow,
                out _);
            bool selectorArrowPressed = xpMousePressed
                && (leftSelectorArrow.Contains(Main.mouseX, Main.mouseY)
                    || rightSelectorArrow.Contains(Main.mouseX, Main.mouseY));

            // The XP box is drawn in the scrolled content area, so use the
            // last frame's bounds here instead of relying on draw-time clicks.
            // This keeps focus reliable even when another UI layer consumes the
            // normal mouse-release flag before the panel is drawn.
            if (selectorArrowPressed)
            {
                // Selector changes are observational. Never let an arrow click
                // commit a partially edited local XP value.
                CancelSariaXpEditing();
                Main.LocalPlayer.mouseInterface = true;
            }
            else if (xpMousePressed)
            {
                bool xpBoxContainsMouse =
                    _contentViewport.Contains(Main.mouseX, Main.mouseY)
                    && _sariaXpInputBox.Contains(Main.mouseX, Main.mouseY);
                if (_editingSariaXp && !xpBoxContainsMouse)
                {
                    // Clicking another debug control or outside the field
                    // commits the value just like pressing Enter.
                    CommitSariaXp();
                }
                else if (xpBoxContainsMouse)
                {
                    FairyPlayer fp = Main.LocalPlayer.GetModPlayer<FairyPlayer>();
                    _editingSariaXp = true;
                    _sariaXpSelectAll = true;
                    _sariaXpText = fp.SariaXp.ToString();
                    Main.LocalPlayer.mouseInterface = true;
                }
            }

            if (!_editingSariaXp)
                return;

            Main.LocalPlayer.mouseInterface = true;

            if (Main.keyState.IsKeyDown(Keys.Escape) && !Main.oldKeyState.IsKeyDown(Keys.Escape))
            {
                _editingSariaXp = false;
                return;
            }

            if (Main.keyState.IsKeyDown(Keys.Enter) && !Main.oldKeyState.IsKeyDown(Keys.Enter))
            {
                CommitSariaXp();
                ConsumeEnterForXpEdit();
                return;
            }

            if (Main.keyState.IsKeyDown(Keys.Back) && !Main.oldKeyState.IsKeyDown(Keys.Back))
            {
                _sariaXpText = _sariaXpSelectAll ? string.Empty
                    : _sariaXpText.Length > 0 ? _sariaXpText[..^1] : string.Empty;
                _sariaXpSelectAll = false;
                return;
            }

            if (Main.keyState.IsKeyDown(Keys.Delete) && !Main.oldKeyState.IsKeyDown(Keys.Delete))
            {
                _sariaXpText = string.Empty;
                _sariaXpSelectAll = false;
                return;
            }

            string typed = Main.GetInputText(string.Empty);
            if (!string.IsNullOrEmpty(typed))
            {
                AppendSariaXpDigits(typed);
                return;
            }

            // Main.GetInputText can be unavailable while another Terraria UI
            // layer owns the text-input buffer. Read number keys directly as a
            // fallback so the debug field remains usable with chat closed.
            Keys[] digitKeys =
            {
                Keys.D0, Keys.D1, Keys.D2, Keys.D3, Keys.D4,
                Keys.D5, Keys.D6, Keys.D7, Keys.D8, Keys.D9,
                Keys.NumPad0, Keys.NumPad1, Keys.NumPad2, Keys.NumPad3, Keys.NumPad4,
                Keys.NumPad5, Keys.NumPad6, Keys.NumPad7, Keys.NumPad8, Keys.NumPad9,
            };
            for (int i = 0; i < digitKeys.Length; i++)
            {
                if (Main.keyState.IsKeyDown(digitKeys[i]) && !Main.oldKeyState.IsKeyDown(digitKeys[i]))
                {
                    AppendSariaXpDigits(((char)('0' + (i % 10))).ToString());
                    break;
                }
            }
        }

        private void AppendSariaXpDigits(string typed)
        {
            foreach (char c in typed)
            {
                if (!char.IsDigit(c))
                    continue;

                if (_sariaXpSelectAll)
                {
                    _sariaXpText = string.Empty;
                    _sariaXpSelectAll = false;
                }
                _sariaXpText += c;
            }
        }

        // ═════════════════════════════════════════════════════════════════════════
        private void DrawPanel(SpriteBatch spriteBatch, List<Projectile> activeSarias)
        {
            int panelX = PanelMarginLeft;
            int panelY = PanelTop;
            Rectangle panelRect = new Rectangle(panelX, panelY, PanelWidth, PanelHeight);

            // ── Panel shell (always visible, outside scissor) ─────────────────────
            DrawRect(spriteBatch, panelRect, PanelBg, PanelBorder);

            string title = "Saria Debug";
            Vector2 titleSize = FontAssets.MouseText.Value.MeasureString(title) * 0.8f;
            Utils.DrawBorderString(spriteBatch, title,
                new Vector2(panelX + (PanelWidth - titleSize.X) / 2f, panelY + 2f),
                new Color(180, 180, 180), 0.8f);
            DrawRect(spriteBatch, new Rectangle(panelX + 4, panelY + 22, PanelWidth - 8, 1),
                     PanelBorder, Color.Transparent);

            // ── Saria selector ────────────────────────────────────────────────────
            ResolveSelectedOrLocalDefault(activeSarias);
            DrawSariaSelector(spriteBatch, panelX, panelY, activeSarias);
            Saria saria = ResolveSelectedSaria(activeSarias);
            DrawRect(spriteBatch,
                new Rectangle(panelX + 4, panelY + ContentStartY - 5, PanelWidth - 8, 1),
                PanelBorder,
                Color.Transparent);

            if (saria == null)
            {
                _scrollDragging = false;
                _sariaXpInputBox = Rectangle.Empty;
                _contentViewport = Rectangle.Empty;
                Utils.DrawBorderString(spriteBatch, "No Saria selected",
                    new Vector2(panelX + 16, panelY + ContentStartY + 10),
                    new Color(150, 190, 155), 0.8f);
                Utils.DrawBorderString(spriteBatch, "Use the green arrows above.",
                    new Vector2(panelX + 16, panelY + ContentStartY + 38),
                    new Color(120, 140, 125), 0.65f);
                return;
            }

            // ── Scrollbar geometry ────────────────────────────────────────────────
            int trackX = panelX + PanelWidth - ScrollBarWidth - ScrollBarPad;
            int trackY = panelY + ContentStartY;
            int trackH = VisibleH;
            _contentViewport = new Rectangle(
                panelX,
                panelY + ContentStartY,
                PanelWidth,
                PanelHeight - ContentStartY);
            int thumbH = Math.Max(20, (int)((float)trackH / ContentTotalH * trackH));
            float thumbFrac = MaxScroll > 0 ? _scrollY / MaxScroll : 0f;
            int thumbY = trackY + (int)(thumbFrac * (trackH - thumbH));

            Rectangle trackRect = new Rectangle(trackX, trackY, ScrollBarWidth, trackH);
            Rectangle thumbRect = new Rectangle(trackX, thumbY, ScrollBarWidth, thumbH);
            bool thumbHovered   = thumbRect.Contains(Main.mouseX, Main.mouseY);

            // Scrollbar drag
            if (thumbHovered && Main.mouseLeft && !_scrollDragging)
            {
                _scrollDragging     = true;
                _scrollDragStartY   = Main.mouseY;
                _scrollDragStartVal = _scrollY;
            }
            if (_scrollDragging)
            {
                if (Main.mouseLeft)
                {
                    float scrollPerPixel = MaxScroll / Math.Max(1f, trackH - thumbH);
                    _scrollY = Math.Clamp(
                        _scrollDragStartVal + (Main.mouseY - _scrollDragStartY) * scrollPerPixel,
                        0, MaxScroll);
                    Main.LocalPlayer.mouseInterface = true;
                }
                else _scrollDragging = false;
            }

            // ── Begin scissored content region ────────────────────────────────────
            // Map the content rect from UI space → device pixel space.
            Vector2 tl = Vector2.Transform(new Vector2(panelX, panelY + ContentStartY), Main.UIScaleMatrix);
            Vector2 br = Vector2.Transform(new Vector2(panelX + PanelWidth, panelY + PanelHeight), Main.UIScaleMatrix);
            Rectangle deviceClip = new Rectangle(
                (int)tl.X, (int)tl.Y,
                Math.Max(1, (int)(br.X - tl.X)),
                Math.Max(1, (int)(br.Y - tl.Y)));

            Rectangle prevScissor = spriteBatch.GraphicsDevice.ScissorRectangle;
            spriteBatch.End();
            spriteBatch.GraphicsDevice.ScissorRectangle = deviceClip;
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend,
                SamplerState.LinearClamp, null,
                new RasterizerState { ScissorTestEnable = true },
                null, Main.UIScaleMatrix);

            // ── All rows (shifted up by _scrollY) ────────────────────────────────
            int scroll = (int)_scrollY;
            int x      = panelX;
            int rowY   = panelY + ContentStartY + FirstRowY - scroll;
            Projectile proj = saria.Projectile;
            bool selectedSariaIsLocal = proj.owner == Main.myPlayer;
            // Testing controls remain deliberately bound to the local player.
            // Selecting another player's Saria is observational only.
            FairyPlayer fp = Main.LocalPlayer.GetModPlayer<FairyPlayer>();
            FairyPlayer selectedOwnerState = Main.player[proj.owner].GetModPlayer<FairyPlayer>();
            bool ownerProgressionKnown = selectedSariaIsLocal
                || Main.netMode != Terraria.ID.NetmodeID.MultiplayerClient
                || selectedOwnerState.HasSariaProgressionSnapshot;

            // Stats
            DrawStatRow(spriteBatch, x, rowY, "Frame",           proj.frame.ToString(),                   FrameColor);          rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Eating",          saria.Eating.ToString(),                 EatingColor);         rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Sleep",           saria.Sleep ? "Yes" : "No",              SleepColor);          rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "CanMove",         saria.CanMove.ToString(),                CanMoveColor);        rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "MoveTimer",       saria.MoveTimerValue.ToString(),         MoveTimerColor);      rowY += RowHeight;

            bool sneezeQueued = saria.IdleAnimator.IsSneezeQueued;
            string sneezeText = sneezeQueued
                ? "QUEUED"
                : $"{saria.IdleAnimator.SneezeTimer:F0} / {saria.IdleAnimator.SneezeThreshold:F0}";
            DrawStatRow(spriteBatch, x, rowY, "Sneeze",          sneezeText,                              SneezeColor);         rowY += RowHeight;

            DrawStatRow(spriteBatch, x, rowY, "BloodSneeze",     saria.BloodSneezeValue ? "Yes" : "No",  BloodSneezeColor);    rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "SneezeBiomeRate", saria.IdleAnimator.SneezeBiomeRate.ToString("F2"), SneezeBiomeRateColor); rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Mood",            saria.Mood.ToString(),                   MoodColor);           rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Cursed",          saria.CursedValue ? "Yes" : "No",        saria.CursedValue ? CursedColor : new Color(140, 140, 140)); rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "ChannelTime",     saria.ChannelTime.ToString(),            ChannelTimeColor);    rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "ChannelState",    saria.ChannelState.ToString(),           ChannelStateColor);   rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "IsCharging",      saria.IsCharging.ToString(),             IsChargingColor);     rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "CantAttackTimer", saria.CantAttackTimer.ToString(),        CantAttackColor);     rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "SicknessBar",     $"{saria.SicknessBar} / 12000",          SicknessBarColor);    rowY += RowHeight;
            string periodTimerValue = selectedSariaIsLocal
                ? saria.PeriodTimerValue.ToString()
                : "?";
            DrawStatRow(spriteBatch, x, rowY, "PeriodTimer",     periodTimerValue,                       PeriodTimerColor);    rowY += RowHeight;
            string decayRateValue;
            if (selectedSariaIsLocal)
            {
                string decaySign = saria.SicknessDecayChange >= 0 ? "+" : "";
                decayRateValue = $"{decaySign}{saria.SicknessDecayChange}/6s";
            }
            else
            {
                decayRateValue = "?";
            }
            DrawStatRow(spriteBatch, x, rowY, "DecayRate",       decayRateValue,                          DecayChangeColor); rowY += RowHeight;
            float dist = Vector2.Distance(proj.Center, Main.player[proj.owner].Center);
            DrawStatRow(spriteBatch, x, rowY, "Dist to Player",  $"{dist:F1}",                            new Color(180, 220, 255)); rowY += RowHeight;

            // Region entity trackers. Attribution here is IDENTICAL to the gate's
            // (CountRegionDisplay = CountRegionSlots rules): vanilla's cap predicate,
            // box membership, nearest-anchor tiebreak in the overlap — so these rows
            // finally agree with what the split actually counts. Each value shows
            // "slots (bodies)": vanilla's cap math runs on npcSlots, and many enemies
            // weigh 0.5/0.75 slots, so 6 visible enemies can legitimately read 5.0 —
            // that's vanilla semantics, not an accounting bug. In multiplayer the
            // caps/fed/global values are pushed from the SERVER (where SpawnNPC and the
            // gate actually run) via SyncSpawnDebug ~1/s; while that feed is fresh the
            // synced values are shown, otherwise the local fallback (single player, or
            // LinkCable off long enough for the feed to lapse).
            int sariaCap   = SariaSpawnSystem.LastSariaCap;
            int playerCap  = SariaSpawnSystem.LastPlayerCap;
            bool serverFed = selectedSariaIsLocal && SariaSpawnSystem.ServerDebugFresh;
            // Caps/fed/merged live where the gate actually runs. In single player that is
            // THIS process, so the statics are always current. On a multiplayer CLIENT
            // they are only ever written by SyncSpawnDebug packets — once that feed
            // lapses (LinkCable off, split idle server-side) the statics just hold
            // whatever the last packet said, silently drifting out of date while events
            // (full moon, sandstorm...) move the real cap. That stale-but-confident
            // display is exactly the "cap doesn't always reflect accurately" report:
            // show "?" instead of a number we cannot vouch for.
            bool capsKnown = Main.netMode != Terraria.ID.NetmodeID.MultiplayerClient || serverFed;
            SariaSpawnSystem.CountRegionDisplay(Main.player[proj.owner].Center, proj.Center,
                out float nearPlayer, out int nearPlayerBodies, out float nearSaria, out int nearSariaBodies);
            if (serverFed)
            {
                // Region slot totals come from the server's own gate computation; the
                // local body tally still gives the "how many do I actually see" number.
                nearPlayer = SariaSpawnSystem.LastPlayerRegionSlots;
                nearSaria  = SariaSpawnSystem.LastSariaRegionSlots;
            }
            // Merged mode: owner and Saria are close enough that both gates use the same
            // shared population (both attributions summed), but each pass keeps its own
            // target. Show one row per pass so a zero player cap and nonzero Saria cap
            // remain visible instead of being hidden behind one larger target.
            // Only honored while the merged flag itself is trustworthy (capsKnown) —
            // a stale merged=true from a lapsed feed must not restyle the rows.
            if (SariaSpawnSystem.LastRegionsMerged && capsKnown)
            {
                float mergedPop = nearPlayer + nearSaria;
                int mergedBodies = nearPlayerBodies + nearSariaBodies;
                DrawStatRow(spriteBatch, x, rowY, "Near Both (P)",
                    $"{mergedPop:F1} ({mergedBodies}) / {playerCap}",
                    mergedPop >= playerCap ? new Color(255, 140, 120) : new Color(180, 220, 255));         rowY += RowHeight;
                DrawStatRow(spriteBatch, x, rowY, "Near Both (S)",
                    $"{mergedPop:F1} ({mergedBodies}) / {sariaCap}",
                    mergedPop >= sariaCap ? new Color(255, 140, 120) : new Color(140, 255, 180));          rowY += RowHeight;
            }
            else
            {
                DrawStatRow(spriteBatch, x, rowY, "Near Player",
                    $"{nearPlayer:F1} ({nearPlayerBodies}) / {(capsKnown ? playerCap.ToString() : "?")}",
                    capsKnown && nearPlayer >= playerCap ? new Color(255, 140, 120) : new Color(180, 220, 255));  rowY += RowHeight;
                DrawStatRow(spriteBatch, x, rowY, "Near Saria",
                    $"{nearSaria:F1} ({nearSariaBodies}) / {(capsKnown ? sariaCap.ToString() : "?")}",
                    capsKnown && nearSaria >= sariaCap ? new Color(255, 140, 120) : new Color(140, 255, 180));    rowY += RowHeight;
            }
            float globalSlots = serverFed ? SariaSpawnSystem.LastGlobalSlotCount : SariaSpawnSystem.CountAllSlots();
            DrawStatRow(spriteBatch, x, rowY, "Global NPCs",
                $"{globalSlots:F1} / {Main.maxNPCs}",
                new Color(210, 210, 140));                                                                 rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Fed(P/S)",
                capsKnown
                    ? $"{SariaSpawnSystem.LastPlayerFedMaxSpawns} / {SariaSpawnSystem.LastSariaFedMaxSpawns}{(serverFed ? " *srv" : "")}"
                    : "? / ?",
                new Color(210, 210, 140));                                                                 rowY += RowHeight;
            int ownerTMPoints = FairyPlayer.CalculateAvailableTMPoints(
                selectedOwnerState.Sarialevel,
                selectedOwnerState.TMPointsUsed);
            DrawStatRow(spriteBatch, x, rowY, "Owner Saria Level",
                ownerProgressionKnown ? selectedOwnerState.Sarialevel.ToString() : "?",
                ST_ForesightMint);                                                                         rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Owner Saria XP",
                ownerProgressionKnown ? selectedOwnerState.SariaXp.ToString() : "?",
                ST_ForesightMint);                                                                         rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Owner TM Points",
                ownerProgressionKnown ? ownerTMPoints.ToString() : "?",
                ownerProgressionKnown && ownerTMPoints > 0
                    ? new Color(120, 255, 160)
                    : new Color(180, 180, 180));                                                             rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Owner TM Used",
                ownerProgressionKnown ? selectedOwnerState.TMPointsUsed.ToString() : "?",
                new Color(255, 210, 120));                                                                  rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Owner Damage Scale",
                saria.CurrentDamageScaleValue.ToString(),
                new Color(255, 170, 100));                                                                  rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "FollowSight",
                saria.FollowSight ? "true" : "false",
                saria.FollowSight ? new Color(120, 255, 200) : ProbeInactiveColor);                                               rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Follow",
                saria.Follow ? $"true ({saria.FollowTrailDotCount}/60)" : "false",
                saria.Follow ? FollowColor : ProbeInactiveColor);                                                                 rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "CursedSeparated",
                saria.CursedSeparated ? "true" : "false",
                saria.CursedSeparated ? new Color(80, 180, 255) : ProbeInactiveColor);                                            rowY += RowHeight + 4;

            // Probe / detection
            DrawSep(spriteBatch, x, rowY); rowY += 9;
            DrawStatRow(spriteBatch, x, rowY, "InWall",
                saria.InWall ? "true" : "false",
                saria.InWall ? new Color(255, 80, 80) : ProbeInactiveColor);                                                      rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "OverallCov",
                $"{saria.DbgOverallCoverage * 100f:F0}%",
                saria.DbgOverallCoverage >= 0.3f ? new Color(255, 140, 40) : ProbeInactiveColor);                                  rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "OrangeCov",
                $"{saria.DbgOrangeCoverage * 100f:F0}%",
                saria.DbgOrangeCoverage >= 0.4f ? new Color(255, 140, 0) : ProbeInactiveColor);                                    rowY += RowHeight;
            string probeText; Color probeColor;
            if (saria.DbgOutOfBounds)           { probeText = "OFF (OOB)"; probeColor = ProbeWallColor; }
            else if (saria.DbgProbesActive) { probeText = "true";     probeColor = ProbeActiveColor; }
            else                                 { probeText = "false";    probeColor = ProbeInactiveColor; }
            DrawStatRow(spriteBatch, x, rowY, "Probe Active",   probeText,                               probeColor);           rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Det: Down",
                saria.DbgDetDown ? "true" : "false",
                saria.DbgDetDown ? ProbeActiveColor : ProbeInactiveColor,
                DetZone(saria.DbgDetDown, saria.DbgDetDownGreen));                                                                rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Det: Down (Y)",
                saria.DbgDetDownYellow ? "true" : "false",
                saria.DbgDetDownYellow ? new Color(255, 220, 0) : ProbeInactiveColor);                                           rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Det: Up",
                saria.DbgDetUp ? "true" : "false",
                saria.DbgDetUp ? ProbeActiveColor : ProbeInactiveColor,
                DetZone(saria.DbgDetUp, saria.DbgDetUpGreen));                                                                    rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Det: Left",
                saria.DbgDetLeft ? "true" : "false",
                saria.DbgDetLeft ? ProbeWallColor : ProbeInactiveColor,
                DetZone(saria.DbgDetLeft, saria.DbgDetLeftGreen));                                                                rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "Det: Right",
                saria.DbgDetRight ? "true" : "false",
                saria.DbgDetRight ? ProbeWallColor : ProbeInactiveColor,
                DetZone(saria.DbgDetRight, saria.DbgDetRightGreen));                                                              rowY += RowHeight + 4;

            // Biome / zones header
            DrawSep(spriteBatch, x, rowY); rowY += 9;
            Utils.DrawBorderString(spriteBatch, "Saria Biome / Zones",
                new Vector2(x + LabelX, rowY), new Color(180, 255, 180), 0.75f);                         rowY += RowHeight;

            DrawBiomeRow(spriteBatch, x, rowY, "Forest",      saria.SariaZoneForest);            rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Snow",        saria.SariaZoneSnow);              rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Jungle",      saria.SariaZoneJungle);            rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Corrupt",     saria.SariaZoneCorrupt);           rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Crimson",     saria.SariaZoneCrimson);           rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Hallow",      saria.SariaZoneHallow);            rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Desert",      saria.SariaZoneDesert);            rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Beach",       saria.SariaZoneBeach);             rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Dungeon",     saria.SariaZoneDungeon);           rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Sandstorm",   saria.SariaZoneSandstorm);         rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Ug.Desert",   saria.SariaZoneUndergroundDesert); rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "GlowMushroom",saria.SariaZoneGlowingMushroom);   rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Graveyard",   saria.SariaZoneGraveyard);         rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Meteor",      saria.SariaZoneMeteor);            rowY += RowHeight + 2;

            DrawSep(spriteBatch, x, rowY); rowY += 9;
            DrawBiomeRow(spriteBatch, x, rowY, "Space",       saria.SariaZoneSpace);       rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "SkyHeight",   saria.SariaZoneSkyHeight);   rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Overworld",   saria.SariaZoneOverworld);   rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Underground", saria.SariaZoneUnderground); rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "DirtLayer",   saria.SariaZoneDirtLayer);   rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "RockLayer",   saria.SariaZoneRockLayer);   rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Underworld",  saria.SariaZoneUnderworld);  rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "Rain",        saria.SariaZoneRain);        rowY += RowHeight + 2;

            DrawSep(spriteBatch, x, rowY); rowY += 9;
            DrawBiomeRow(spriteBatch, x, rowY, "Campfire",     saria.SariaHasCampfire);     rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "HeartLantern", saria.SariaHasHeartLantern); rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "StarInBottle", saria.SariaHasStarInBottle); rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "WaterCandle",  saria.SariaHasWaterCandle);  rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "PeaceCandle",  saria.SariaHasPeaceCandle);  rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "ReajCandle",   saria.SariaHasReajCandle);    rowY += RowHeight;
            DrawBiomeRow(spriteBatch, x, rowY, "CalmingCandle",saria.SariaHasCalmMindCandle);rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "RareCloudRate",
                $"{SariaCloudSystem.CurrentRareCloudRatePercent}%",
                new Color(180, 220, 255));                                                        rowY += RowHeight;

            // Dialogue state
            DrawSep(spriteBatch, x, rowY); rowY += 9;
            Utils.DrawBorderString(spriteBatch, "Local Dialogue",
                new Vector2(x + LabelX, rowY), new Color(200, 180, 255), 0.75f);             rowY += RowHeight;

            bool dlgActive   = SariaUISystem.IsDialogueActive;
            bool ctActive    = SariaUISystem.IsCutsceneActive;
            string activeId  = SariaUISystem.ActiveCutsceneID ?? "—";
            DrawStatRow(spriteBatch, x, rowY, "IsDialogue",
                dlgActive ? "YES" : "no",
                dlgActive ? DialogueActiveColor : DialogueInactiveColor);                     rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "IsCutscene",
                ctActive ? "YES" : "no",
                ctActive ? DialogueActiveColor : DialogueInactiveColor);                      rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "ActiveCutscene",
                activeId,
                DialogueSelectorColor);                                                        rowY += RowHeight;
            DrawDualRow(spriteBatch, x, rowY, "InteractionCooldown",
                fp.totalTalkingTime.ToString(), fp.smallTalkingTime.ToString(),
                ST_LurantisPink,
                ST_GerudoOrange,
                ST_SkullkidRed);                                                               rowY += RowHeight;
            DrawStatRow(spriteBatch, x, rowY, "DialogueTimer",
                SariaUISystem.TalkingTimer.ToString(),
                DialogueTimerColor);                                                           rowY += RowHeight;
            bool canInteract = InteractionManager.CanTriggerInteractive(fp);
            DrawStatRow(spriteBatch, x, rowY, "CanInteract",
                canInteract ? "YES" : "no",
                canInteract ? DialogueActiveColor : DialogueInactiveColor);                    rowY += RowHeight;

            // Sandstorm repeat counter
            DrawSep(spriteBatch, x, rowY); rowY += 9;
            int repeatCount = SariaMod.SandstormRepeatCount;
            DrawStatRow(spriteBatch, x, rowY, "SandstormRepeat",
                repeatCount.ToString(),
                repeatCount > 0 ? new Color(255, 200, 80) : new Color(140, 140, 140));        rowY += RowHeight;

            // Pending cutscene timers
            DrawSep(spriteBatch, x, rowY); rowY += 9;
            Utils.DrawBorderString(spriteBatch, "Local Pending Cutscenes",
                new Vector2(x + LabelX, rowY), new Color(255, 210, 120), 0.75f);            rowY += RowHeight;
            var tracker = Main.LocalPlayer.GetModPlayer<SariaInteractionTrackerPlayer>();
            if (tracker.PendingCutscenes.Count == 0)
            {
                DrawStatRow(spriteBatch, x, rowY, "  (none)", "", new Color(100, 100, 100)); rowY += RowHeight;
            }
            else
            {
                foreach (var pc in tracker.PendingCutscenes)
                {
                    int secsLeft = (int)(pc.RemainingTime / 60.0);
                    Color timeColor = secsLeft > 120 ? new Color(120, 220, 120)
                                    : secsLeft > 30  ? new Color(255, 200, 80)
                                    : new Color(255, 80, 80);
                    DrawStatRow(spriteBatch, x, rowY,
                        pc.ID ?? "?",
                        $"{secsLeft}s",
                        timeColor);                                                          rowY += RowHeight;
                }
            }

            // Upgrades testing toggle
            DrawSep(spriteBatch, x, rowY); rowY += 9;
            Utils.DrawBorderString(spriteBatch, "Local Upgrades (Testing)",
                new Vector2(x + LabelX, rowY), new Color(255, 200, 80), 0.75f);             rowY += RowHeight;

            Utils.DrawBorderString(spriteBatch, "── Base (All Forms) ──",
                new Vector2(x + LabelX + 4, rowY), new Color(180, 180, 200), 0.7f);        rowY += RowHeight;
            for (int i = 0; i < 3; i++)
                rowY = DrawUpgradeToggle(spriteBatch, x, rowY, UpgradeLabels[i].Index, UpgradeLabels[i].Label, fp);

            string[] formHeaders = { "── Psychic ──", "── Water ──", "── Fire ──",
                "── Electric ──", "── Rock ──", "── Bug ──", "── Ghost ──" };
            int startIdx = 3;
            foreach (string header in formHeaders)
            {
                Utils.DrawBorderString(spriteBatch, header,
                    new Vector2(x + LabelX + 4, rowY), new Color(180, 180, 200), 0.7f);   rowY += RowHeight;
                for (int j = 0; j < 3; j++)
                {
                    rowY = DrawUpgradeToggle(spriteBatch, x, rowY,
                        UpgradeLabels[startIdx].Index, UpgradeLabels[startIdx].Label, fp);
                    startIdx++;
                }
            }

            // TM unlock override grid. These toggles directly force the unlock flags
            // and intentionally do not spend or refund real TM points.
            DrawSep(spriteBatch, x, rowY); rowY += 9;
            Utils.DrawBorderString(spriteBatch, "Local TM Unlocks (Fake)",
                new Vector2(x + LabelX, rowY), new Color(255, 200, 80), 0.75f);             rowY += RowHeight;
            rowY = DrawTmUnlockGrid(spriteBatch, x, rowY, fp);

            DrawStatRow(spriteBatch, x, rowY, "Local TM Points",
                fp.TMPoints.ToString(),
                fp.TMPoints > 0 ? new Color(120, 255, 160) : new Color(180, 180, 180));                    rowY += RowHeight;
            rowY = DrawSariaLevelAdjust(spriteBatch, x, rowY, fp);
            rowY = DrawSariaXpInput(spriteBatch, x, rowY, fp);

            // ── Restore scissor
            spriteBatch.End();
            spriteBatch.GraphicsDevice.ScissorRectangle = prevScissor;
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend,
                SamplerState.LinearClamp, null, null, null, Main.UIScaleMatrix);

            DrawRect(spriteBatch, trackRect, ScrollTrackColor, Color.Transparent);
            DrawRect(spriteBatch, thumbRect,
                     thumbHovered || _scrollDragging ? ScrollThumbHover : ScrollThumbColor,
                     Color.Transparent);
        }

        // ── Sub-draw helpers ──────────────────────────────────────────────────────
        private void DrawSariaSelector(
            SpriteBatch spriteBatch,
            int panelX,
            int panelY,
            List<Projectile> activeSarias)
        {
            GetSelectorRectangles(
                panelX,
                panelY,
                out Rectangle leftArrow,
                out Rectangle rightArrow,
                out Rectangle slot);

            bool enabled = activeSarias.Count > 0;
            bool leftHover = leftArrow.Contains(Main.mouseX, Main.mouseY);
            bool rightHover = rightArrow.Contains(Main.mouseX, Main.mouseY);

            if (enabled && leftHover && Main.mouseLeft && Main.mouseLeftRelease)
            {
                CycleSelectedSaria(-1, activeSarias);
                Main.mouseLeftRelease = false;
            }
            else if (enabled && rightHover && Main.mouseLeft && Main.mouseLeftRelease)
            {
                CycleSelectedSaria(1, activeSarias);
                Main.mouseLeftRelease = false;
            }

            Color leftColor = !enabled
                ? SelectorGreenMuted
                : leftHover ? SelectorGreenHover : SelectorGreen;
            Color rightColor = !enabled
                ? SelectorGreenMuted
                : rightHover ? SelectorGreenHover : SelectorGreen;
            DrawRect(spriteBatch, leftArrow,
                leftHover && enabled ? ButtonBgHover : ButtonBg,
                leftColor);
            DrawRect(spriteBatch, rightArrow,
                rightHover && enabled ? ButtonBgHover : ButtonBg,
                rightColor);
            DrawCenteredFittedText(spriteBatch, "<", leftArrow, leftColor, 0.9f);
            DrawCenteredFittedText(spriteBatch, ">", rightArrow, rightColor, 0.9f);

            DrawRect(spriteBatch, slot, SelectorSlotBg, SelectorGreen);
            DrawCenteredFittedText(
                spriteBatch,
                GetSelectedSariaLabel(activeSarias),
                slot,
                SelectorGreenHover,
                0.72f);

            if (leftHover || rightHover || slot.Contains(Main.mouseX, Main.mouseY))
                Main.LocalPlayer.mouseInterface = true;
        }

        private static void GetSelectorRectangles(
            int panelX,
            int panelY,
            out Rectangle leftArrow,
            out Rectangle rightArrow,
            out Rectangle slot)
        {
            int selectorY = panelY + SelectorTopOffset;
            leftArrow = new Rectangle(
                panelX + SelectorSidePad,
                selectorY,
                SelectorArrowWidth,
                SelectorHeight);
            rightArrow = new Rectangle(
                panelX + PanelWidth - SelectorSidePad - SelectorArrowWidth,
                selectorY,
                SelectorArrowWidth,
                SelectorHeight);
            slot = new Rectangle(
                leftArrow.Right + SelectorGap,
                selectorY,
                rightArrow.Left - leftArrow.Right - SelectorGap * 2,
                SelectorHeight);
        }

        private string GetSelectedSariaLabel(List<Projectile> activeSarias)
        {
            for (int i = 0; i < activeSarias.Count; i++)
            {
                Projectile projectile = activeSarias[i];
                if (projectile.owner != _selectedSariaOwner
                    || projectile.identity != _selectedSariaIdentity
                    || !ReferenceEquals(projectile.ModProjectile, _selectedSariaInstance))
                {
                    continue;
                }

                Player owner = Main.player[projectile.owner];
                string ownerName = string.IsNullOrWhiteSpace(owner.name)
                    ? $"Player {projectile.owner + 1}"
                    : owner.name.Trim();
                if (ownerName.Length > 16)
                    ownerName = ownerName[..13] + "...";
                string localMarker = projectile.owner == Main.myPlayer ? " (You)" : string.Empty;
                return $"P{projectile.owner + 1}: {ownerName}{localMarker} #{projectile.identity}";
            }

            return "None";
        }

        private static void DrawCenteredFittedText(
            SpriteBatch spriteBatch,
            string text,
            Rectangle bounds,
            Color color,
            float maximumScale)
        {
            Vector2 naturalSize = FontAssets.MouseText.Value.MeasureString(text);
            float availableWidth = Math.Max(1f, bounds.Width - 8f);
            float scale = naturalSize.X > 0f
                ? Math.Min(maximumScale, availableWidth / naturalSize.X)
                : maximumScale;
            Vector2 size = naturalSize * scale;
            Utils.DrawBorderString(
                spriteBatch,
                text,
                new Vector2(
                    bounds.X + (bounds.Width - size.X) * 0.5f,
                    bounds.Y + (bounds.Height - size.Y) * 0.5f),
                color,
                scale);
        }

        private void DrawToggleButton(SpriteBatch spriteBatch)
        {
            int x = ButtonMarginLeft;
            int y = Main.screenHeight - ButtonMarginBottom - ButtonHeight;
            Rectangle btn = new Rectangle(x, y, ButtonWidth, ButtonHeight);
            bool hover = btn.Contains(Main.mouseX, Main.mouseY);
            if (hover && Main.mouseLeft && Main.mouseLeftRelease)
            {
                PanelOpen = !PanelOpen;
                if (!PanelOpen)
                    CancelSariaXpEditing();
                Main.mouseLeftRelease = false;
            }
            DrawRect(spriteBatch, btn, hover ? ButtonBgHover : ButtonBg, PanelBorder);
            string label = PanelOpen ? "Debug [x]" : "Debug";
            Vector2 sz = FontAssets.MouseText.Value.MeasureString(label) * 0.75f;
            Utils.DrawBorderString(spriteBatch, label,
                new Vector2(x + (ButtonWidth - sz.X) / 2f, y + (ButtonHeight - sz.Y) / 2f), ButtonText, 0.75f);
            if (hover) Main.LocalPlayer.mouseInterface = true;
        }

        private void CancelSariaXpEditing()
        {
            _editingSariaXp = false;
            _sariaXpSelectAll = false;
            _sariaXpInputBox = Rectangle.Empty;
            _contentViewport = Rectangle.Empty;
        }

        private void DrawEyeButton(SpriteBatch spriteBatch)
        {
            int x = EyeButtonMarginLeft;
            int y = Main.screenHeight - ButtonMarginBottom - ButtonHeight;
            Rectangle btn = new Rectangle(x, y, EyeButtonWidth, ButtonHeight);
            bool hover  = btn.Contains(Main.mouseX, Main.mouseY);
            bool active = SariaDebugUISystem.HitboxVisible;
            if (hover && Main.mouseLeft && Main.mouseLeftRelease) { SariaDebugUISystem.HitboxVisible = !active; Main.mouseLeftRelease = false; }
            DrawRect(spriteBatch, btn,
                active ? new Color(40, 90, 40, 230) : (hover ? ButtonBgHover : ButtonBg),
                active ? new Color(80, 200, 80, 255) : PanelBorder);
            Vector2 sz = FontAssets.MouseText.Value.MeasureString("👁") * 0.85f;
            Utils.DrawBorderString(spriteBatch, "👁",
                new Vector2(x + (EyeButtonWidth - sz.X) / 2f, y + (ButtonHeight - sz.Y) / 2f),
                active ? new Color(120, 255, 120) : ButtonText, 0.85f);
            if (hover) Main.LocalPlayer.mouseInterface = true;
        }

        private void DrawBiomeRow(SpriteBatch spriteBatch, int panelX, int rowY, string label, bool active)
        {
            Utils.DrawBorderString(spriteBatch, label,
                new Vector2(panelX + LabelX, rowY),
                active ? new Color(140, 230, 140) : new Color(140, 140, 140), 0.8f);
            Utils.DrawBorderString(spriteBatch, active ? "YES" : "no",
                new Vector2(panelX + ValueX, rowY),
                active ? new Color(100, 255, 120) : new Color(90, 90, 90), 0.8f);
        }

        private void DrawStatRow(SpriteBatch spriteBatch, int panelX, int rowY,
                                  string label, string value, Color labelColor, string zone = null)
        {
            Utils.DrawBorderString(spriteBatch, label, new Vector2(panelX + LabelX, rowY), labelColor, 0.8f);
            Utils.DrawBorderString(spriteBatch, value, new Vector2(panelX + ValueX,  rowY), ValueColor, 0.8f);
            if (zone != null)
            {
                Color zc = zone switch { "Both" => new Color(255,180,60), "Pink" => new Color(255,120,200), "Green" => new Color(100,255,140), _ => ProbeInactiveColor };
                Utils.DrawBorderString(spriteBatch, zone, new Vector2(panelX + ValueX + 48, rowY), zc, 0.8f);
            }
        }

        private void DrawDualRow(SpriteBatch spriteBatch, int panelX, int rowY,
                                   string label, string val1, string val2, Color labelColor,
                                   Color val1Color = default, Color val2Color = default)
        {
            if (val1Color == default) val1Color = ST_StalfosGrey;
            if (val2Color == default) val2Color = ST_StalfosGrey;
            Utils.DrawBorderString(spriteBatch, label, new Vector2(panelX + LabelX, rowY), labelColor, 0.8f);
            Utils.DrawBorderString(spriteBatch, val1,  new Vector2(panelX + ValueX, rowY), val1Color, 0.8f);
            Vector2 v1Size = FontAssets.MouseText.Value.MeasureString(val1) * 0.8f;
            Utils.DrawBorderString(spriteBatch, $"/ {val2}", new Vector2(panelX + ValueX + v1Size.X + 4, rowY), val2Color, 0.8f);
        }

        private int DrawUpgradeToggle(SpriteBatch spriteBatch, int panelX, int rowY, int upgradeIndex, string label, FairyPlayer fp)
        {
            bool implemented = IsUpgradeImplemented(upgradeIndex);
            bool val = GetUpgradeBool(fp, upgradeIndex);
            Rectangle btn = new Rectangle(panelX + ValueX - 10, rowY, 50, RowHeight);
            bool hover = _contentViewport.Contains(Main.mouseX, Main.mouseY)
                && btn.Contains(Main.mouseX, Main.mouseY);
            if (implemented && hover && Main.mouseLeft && Main.mouseLeftRelease)
            {
                SetUpgradeBool(fp, upgradeIndex, !val);
                Main.mouseLeftRelease = false;
            }

            Color labelColor = implemented
                ? (val ? new Color(100, 255, 120) : new Color(140, 140, 140))
                : new Color(80, 80, 85);
            Utils.DrawBorderString(spriteBatch, label,
                new Vector2(panelX + LabelX, rowY),
                labelColor, 0.8f);
            string status = implemented ? (val ? "ON" : "OFF") : "N/A";
            Color statusColor = implemented
                ? (val ? new Color(80, 220, 80) : new Color(120, 120, 120))
                : new Color(70, 70, 75);
            Color buttonColor = implemented
                ? (hover ? ButtonBgHover : ButtonBg)
                : new Color(35, 35, 40, 220);
            DrawRect(spriteBatch, btn, buttonColor, statusColor);
            Vector2 sz = FontAssets.MouseText.Value.MeasureString(status) * 0.75f;
            Utils.DrawBorderString(spriteBatch, status,
                new Vector2(btn.X + (btn.Width - sz.X) / 2f, btn.Y + (btn.Height - sz.Y) / 2f),
                statusColor, 0.75f);
            if (hover) Main.LocalPlayer.mouseInterface = true;
            return rowY + RowHeight;
        }

        private static bool IsUpgradeImplemented(int index)
            => ImplementedUpgradeIndices.Contains(index);

        private int DrawTmUnlockGrid(SpriteBatch spriteBatch, int panelX, int rowY, FairyPlayer fp)
        {
            foreach (TmUnlockEntry entry in TmUnlockEntries)
            {
                Utils.DrawBorderString(spriteBatch, $"── {entry.Name} ──",
                    new Vector2(panelX + LabelX + 4, rowY),
                    new Color(180, 180, 200), 0.7f);
                rowY += RowHeight;
                rowY = DrawTmUnlockRow(spriteBatch, panelX, rowY, "Form Unlock",
                    entry.GetForm(fp), entry.FormLocked, entry.SetForm, fp);
                rowY = DrawTmUnlockRow(spriteBatch, panelX, rowY, "Charge Attack",
                    entry.GetCharge(fp), false, entry.SetCharge, fp);
            }

            return rowY;
        }

        private int DrawTmUnlockRow(SpriteBatch spriteBatch, int panelX, int rowY, string label,
                                    bool value, bool locked, Action<FairyPlayer, bool> setter, FairyPlayer fp)
        {
            Utils.DrawBorderString(spriteBatch, label,
                new Vector2(panelX + LabelX, rowY),
                value ? new Color(100, 255, 120) : new Color(140, 140, 140), 0.8f);
            DrawTmUnlockCell(spriteBatch,
                new Rectangle(panelX + ValueX - 10, rowY, 50, RowHeight),
                value, locked, setter, fp);
            return rowY + RowHeight;
        }

        private void DrawTmUnlockCell(SpriteBatch spriteBatch, Rectangle button, bool value,
                                      bool locked, Action<FairyPlayer, bool> setter, FairyPlayer fp)
        {
            bool hover = _contentViewport.Contains(Main.mouseX, Main.mouseY)
                && button.Contains(Main.mouseX, Main.mouseY);
            if (!locked && hover && Main.mouseLeft && Main.mouseLeftRelease)
            {
                setter(fp, !value);
                Main.mouseLeftRelease = false;
                value = !value;
            }

            Color statusColor = locked
                ? new Color(120, 180, 220)
                : value ? new Color(80, 220, 80) : new Color(120, 120, 120);
            DrawRect(spriteBatch, button, hover && !locked ? ButtonBgHover : ButtonBg, statusColor);
            string status = locked ? "ON" : (value ? "ON" : "OFF");
            Vector2 size = FontAssets.MouseText.Value.MeasureString(status) * 0.65f;
            Utils.DrawBorderString(spriteBatch, status,
                new Vector2(button.X + (button.Width - size.X) / 2f,
                            button.Y + (button.Height - size.Y) / 2f),
                statusColor, 0.65f);
            if (hover)
                Main.LocalPlayer.mouseInterface = true;
        }

        private int DrawSariaLevelAdjust(SpriteBatch spriteBatch, int panelX, int rowY, FairyPlayer fp)
        {
            Utils.DrawBorderString(spriteBatch, "Local Saria Level",
                new Vector2(panelX + LabelX, rowY + 4), ST_ForesightMint, 0.8f);

            Rectangle minus = new Rectangle(panelX + ValueX - 10, rowY, 30, RowHeight);
            Rectangle plus = new Rectangle(minus.Right + 4, rowY, 30, RowHeight);
            bool mouseInsideContent = _contentViewport.Contains(Main.mouseX, Main.mouseY);
            bool minusHover = mouseInsideContent && minus.Contains(Main.mouseX, Main.mouseY);
            bool plusHover = mouseInsideContent && plus.Contains(Main.mouseX, Main.mouseY);
            if (minusHover && Main.mouseLeft && Main.mouseLeftRelease)
            {
                fp.Sarialevel = Math.Max(0, fp.Sarialevel - 1);
                Main.mouseLeftRelease = false;
            }
            if (plusHover && Main.mouseLeft && Main.mouseLeftRelease)
            {
                fp.Sarialevel = Math.Min(6, fp.Sarialevel + 1);
                Main.mouseLeftRelease = false;
            }

            DrawSmallButton(spriteBatch, minus, "-", minusHover, fp.Sarialevel > 0);
            DrawSmallButton(spriteBatch, plus, "+", plusHover, fp.Sarialevel < 6);
            Utils.DrawBorderString(spriteBatch, fp.Sarialevel.ToString(),
                new Vector2(plus.Right + 8, rowY + 4), ValueColor, 0.8f);
            if (minusHover || plusHover)
                Main.LocalPlayer.mouseInterface = true;
            return rowY + RowHeight;
        }

        private int DrawSariaXpInput(SpriteBatch spriteBatch, int panelX, int rowY, FairyPlayer fp)
        {
            Utils.DrawBorderString(spriteBatch, "Local Saria XP",
                new Vector2(panelX + LabelX, rowY + 2), ST_ForesightMint, 0.8f);

            // Give the label its own row so the input can use the full content
            // width without being clipped by the panel's right edge.
            rowY += RowHeight;
            Rectangle box = new Rectangle(panelX + LabelX, rowY,
                PanelWidth - LabelX - 28, RowHeight);
            _sariaXpInputBox = Rectangle.Intersect(box, _contentViewport);
            bool hover = _sariaXpInputBox.Contains(Main.mouseX, Main.mouseY);
            DrawRect(spriteBatch, box, hover || _editingSariaXp ? ButtonBgHover : ButtonBg,
                _editingSariaXp ? ST_ForesightMint : PanelBorder);
            string text = _editingSariaXp ? _sariaXpText : fp.SariaXp.ToString();
            if (string.IsNullOrEmpty(text) && !_editingSariaXp)
                text = "0";
            if (_editingSariaXp && (Main.GameUpdateCount / 30) % 2 == 0)
                text += "|";
            Utils.DrawBorderString(spriteBatch, text,
                new Vector2(box.X + 7, box.Y + 4), ValueColor, 0.75f);
            if (hover || _editingSariaXp)
                Main.LocalPlayer.mouseInterface = true;
            return rowY + RowHeight;
        }

        private void CommitSariaXp()
        {
            FairyPlayer fp = Main.LocalPlayer.GetModPlayer<FairyPlayer>();
            if (!int.TryParse(_sariaXpText, out int xp) || xp < 0)
                xp = 0;
            fp.SariaXp = xp;
            _editingSariaXp = false;
            _sariaXpSelectAll = false;
        }

        private static void ConsumeEnterForXpEdit()
        {
            // Prevent Terraria's global Enter handler from opening chat after
            // the XP editor has already handled the key.
            Main.inputTextEnter = false;
            Main.chatRelease = false;
            Main.ClosePlayerChat();
        }

        private void DrawSmallButton(SpriteBatch spriteBatch, Rectangle button, string label, bool hover, bool enabled)
        {
            Color color = enabled ? ButtonText : new Color(90, 90, 90);
            DrawRect(spriteBatch, button, hover && enabled ? ButtonBgHover : ButtonBg, color);
            Vector2 size = FontAssets.MouseText.Value.MeasureString(label) * 0.8f;
            Utils.DrawBorderString(spriteBatch, label,
                new Vector2(button.X + (button.Width - size.X) / 2f,
                            button.Y + (button.Height - size.Y) / 2f),
                color, 0.8f);
        }

        private static bool GetUpgradeBool(FairyPlayer fp, int index)
        {
            return index switch
            {
                1  => fp.SariaUpgrade1,  2  => fp.SariaUpgrade2,  3  => fp.SariaUpgrade3,
                4  => fp.SariaUpgrade4,  5  => fp.SariaUpgrade5,  6  => fp.SariaUpgrade6,
                7  => fp.SariaUpgrade7,  8  => fp.SariaUpgrade8,  9  => fp.SariaUpgrade9,
                10 => fp.SariaUpgrade10, 11 => fp.SariaUpgrade11, 12 => fp.SariaUpgrade12,
                13 => fp.SariaUpgrade13, 14 => fp.SariaUpgrade14, 15 => fp.SariaUpgrade15,
                16 => fp.SariaUpgrade16, 17 => fp.SariaUpgrade17, 18 => fp.SariaUpgrade18,
                19 => fp.SariaUpgrade19, 20 => fp.SariaUpgrade20, 21 => fp.SariaUpgrade21,
                22 => fp.SariaUpgrade22, 23 => fp.SariaUpgrade23, 24 => fp.SariaUpgrade24,
                _ => false,
            };
        }

        private static void SetUpgradeBool(FairyPlayer fp, int index, bool value)
        {
            switch (index)
            {
                case 1:  fp.SariaUpgrade1 = value; break;
                case 2:  fp.SariaUpgrade2 = value; break;
                case 3:  fp.SariaUpgrade3 = value; break;
                case 4:  fp.SariaUpgrade4 = value; break;
                case 5:  fp.SariaUpgrade5 = value; break;
                case 6:  fp.SariaUpgrade6 = value; break;
                case 7:  fp.SariaUpgrade7 = value; break;
                case 8:  fp.SariaUpgrade8 = value; break;
                case 9:  fp.SariaUpgrade9 = value; break;
                case 10: fp.SariaUpgrade10 = value; break;
                case 11: fp.SariaUpgrade11 = value; break;
                case 12: fp.SariaUpgrade12 = value; break;
                case 13: fp.SariaUpgrade13 = value; break;
                case 14: fp.SariaUpgrade14 = value; break;
                case 15: fp.SariaUpgrade15 = value; break;
                case 16: fp.SariaUpgrade16 = value; break;
                case 17: fp.SariaUpgrade17 = value; break;
                case 18: fp.SariaUpgrade18 = value; break;
                case 19: fp.SariaUpgrade19 = value; break;
                case 20: fp.SariaUpgrade20 = value; break;
                case 21: fp.SariaUpgrade21 = value; break;
                case 22: fp.SariaUpgrade22 = value; break;
                case 23: fp.SariaUpgrade23 = value; break;
                case 24: fp.SariaUpgrade24 = value; break;
            }
        }

        private void DrawSep(SpriteBatch spriteBatch, int panelX, int rowY)
            => DrawRect(spriteBatch, new Rectangle(panelX + 4, rowY, PanelWidth - 8, 1), PanelBorder, Color.Transparent);

        private static string DetZone(bool pink, bool green)
        {
            if (pink && green) return "Both";
            if (pink)          return "Pink";
            if (green)         return "Green";
            return "None";
        }

        private void DrawRect(SpriteBatch spriteBatch, Rectangle rect, Color fill, Color border)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            spriteBatch.Draw(pixel, rect, fill);
            if (border != Color.Transparent)
            {
                spriteBatch.Draw(pixel, new Rectangle(rect.X,          rect.Y,          rect.Width, 1), border);
                spriteBatch.Draw(pixel, new Rectangle(rect.X,          rect.Bottom - 1, rect.Width, 1), border);
                spriteBatch.Draw(pixel, new Rectangle(rect.X,          rect.Y,          1, rect.Height), border);
                spriteBatch.Draw(pixel, new Rectangle(rect.Right - 1,  rect.Y,          1, rect.Height), border);
            }
        }
    }
}
