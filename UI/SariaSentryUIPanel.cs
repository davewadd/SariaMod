using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using SariaMod.Diagnostics;
using SariaMod.Items.zTalking;

namespace SariaMod.UI
{
    public sealed class SariaSentryUIPanel : UIState
    {
        private const int HeaderHeight = 36;
        private const int HeaderGap = 4;
        private const int RowHeight = 44;
        private const int FooterHeight = 22;
        private const int ScrollbarWidth = 10;
        private const int ScrollEdgeHeight = 10;
        private static readonly Color TextColor = new Color(239, 230, 216);
        private static readonly Color TitleColor = new Color(164, 20, 38);
        private static readonly Color MutedColor = new Color(195, 178, 167);
        private static readonly Color HoverColor = new Color(255, 238, 208);
        private static readonly RasterizerState ClipRasterizer = new RasterizerState { ScissorTestEnable = true };

        private SariaSentryPlayer settings;
        private Rectangle titleBounds, collapseBounds, bodyBounds, bodyClip, viewport, track, resizeGrip;
        private Rectangle topScrollEdge, bottomScrollEdge;
        private Rectangle screenBounds;
        private int width, height;
        private float openAmount = 1f;
        private bool? mapCollapsed;
        private float scrollY;
        private SariaScrollMotion scrollMotion;
        private float previousMaxScroll;
        private bool leftWasDown;
        private bool dragging, resizing, scrolling;
        private bool opensUpward, resizeUpward;
        private Vector2 dragOffset, resizeStartMouse, resizeStartSize;
        private float scrollGrabOffset;
        private string bindingId;
        private bool waitForKeyRelease;
        private string hoveredControl;

        public bool IsBindingKey => bindingId != null;
        public bool IsCollapsed => mapCollapsed ?? settings?.Collapsed ?? false;
        internal Rectangle HeaderBounds => Rectangle.Union(titleBounds, collapseBounds);
        private float ContentHeight => SariaSentryUISystem.Entries.Count * RowHeight;
        private float MaxScroll => Math.Max(0f, ContentHeight - viewport.Height);
        private Point Mouse => Vector2.Transform(new Vector2(PlayerInput.MouseX, PlayerInput.MouseY),
            Matrix.Invert(Main.UIScaleMatrix)).ToPoint();
        public bool CapturesMouse => !Main.hideUI && (dragging || resizing || scrolling
            || titleBounds.Contains(Mouse) || collapseBounds.Contains(Mouse)
            || (bodyClip.Contains(Mouse) && (opensUpward ? Mouse.Y < titleBounds.Top : Mouse.Y >= titleBounds.Bottom)));

        public void Reset()
        {
            settings = null;
            mapCollapsed = null;
            scrollY = previousMaxScroll = 0f;
            CancelInteractions();
        }

        public void Hide()
        {
            CancelInteractions();
            // Finish any slide before the panel becomes visible again.
            if (settings != null) openAmount = IsCollapsed ? 0f : 1f;
        }

        public void SetMapOpen(bool mapOpen)
        {
            if (mapOpen == mapCollapsed.HasValue) return;
            bool wasCollapsed = IsCollapsed;
            // Every map session starts expanded without changing the saved gameplay
            // layout; leaving the map returns to the saved layout.
            mapCollapsed = mapOpen ? false : null;
            // Either change happens the normal way: Update slides openAmount, with
            // the same sound as the expand/collapse button.
            if (IsCollapsed != wasCollapsed)
                SoundEngine.PlaySound(IsCollapsed ? SoundID.MenuClose : SoundID.MenuOpen);
            CancelInteractions();
            PrepareLayout();
        }

        public void ToggleCollapsed()
        {
            if (settings == null) return;
            bool collapsed = !IsCollapsed;
            if (mapCollapsed.HasValue)
                mapCollapsed = collapsed;
            else
                settings.Collapsed = collapsed;
            string previousHover = hoveredControl;
            CancelInteractions();
            hoveredControl = previousHover;
            SoundEngine.PlaySound(collapsed ? SoundID.MenuClose : SoundID.MenuOpen);
        }

        public void CancelInteractions()
        {
            scrollMotion.Reset();
            dragging = resizing = scrolling = false;
            bindingId = null;
            waitForKeyRelease = false;
            hoveredControl = null;
            leftWasDown = Main.mouseLeft;
        }

        public void PrepareLayout()
        {
            SariaSentryPlayer current = Main.LocalPlayer.GetModPlayer<SariaSentryPlayer>();
            if (!ReferenceEquals(settings, current))
            {
                settings = current;
                mapCollapsed = null;
                openAmount = settings.Collapsed ? 0f : 1f;
                scrollY = previousMaxScroll = 0f;
                CancelInteractions();
            }

            Matrix inverse = Matrix.Invert(Main.UIScaleMatrix);
            Point topLeft = Vector2.Transform(Vector2.Zero, inverse).ToPoint();
            Vector2 originalSize = new Vector2(PlayerInput.OriginalScreenSize.X, PlayerInput.OriginalScreenSize.Y);
            if (originalSize.X <= 0f || originalSize.Y <= 0f)
                originalSize = new Vector2(Main.screenWidth, Main.screenHeight);
            Point bottomRight = Vector2.Transform(originalSize, inverse).ToPoint();
            screenBounds = new Rectangle(topLeft.X, topLeft.Y,
                Math.Max(1, bottomRight.X - topLeft.X), Math.Max(1, bottomRight.Y - topLeft.Y));
            width = (int)Math.Clamp(settings.PanelWidth, Math.Min(220, screenBounds.Width), screenBounds.Width);
            int availableHeight = Math.Max(1, screenBounds.Height - HeaderHeight - HeaderGap);
            height = (int)Math.Clamp(settings.PanelHeight, Math.Min(130, availableHeight), availableHeight);
            int titleWidth = Math.Min(196, Math.Max(20, width - 40));
            int headerWidth = titleWidth + 4 + 36;
            settings.PanelX = Math.Clamp(settings.PanelX, screenBounds.Left, Math.Max(screenBounds.Left, screenBounds.Right - headerWidth));
            settings.PanelY = Math.Clamp(settings.PanelY, screenBounds.Top,
                Math.Max(screenBounds.Top, screenBounds.Bottom - HeaderHeight));
            int x = (int)settings.PanelX, y = (int)settings.PanelY;
            titleBounds = new Rectangle(x, y, titleWidth, HeaderHeight);
            collapseBounds = new Rectangle(titleBounds.Right + 4, y + (HeaderHeight - 36) / 2, 36, 36);
            int below = screenBounds.Bottom - titleBounds.Bottom;
            int above = titleBounds.Top - screenBounds.Top;
            opensUpward = resizing ? resizeUpward : below < height + HeaderGap;
            height = Math.Min(height, Math.Max(1, (opensUpward ? above : below) - HeaderGap));
            int bodyX = Math.Clamp(x, screenBounds.Left, Math.Max(screenBounds.Left, screenBounds.Right - width));
            int retractEdge = opensUpward ? titleBounds.Top + SariaPanelSkin.Border : titleBounds.Bottom - SariaPanelSkin.Border;
            int travel = height + HeaderGap + SariaPanelSkin.Border;
            int visibleHeight = (int)Math.Round(travel * openAmount);
            bodyBounds = new Rectangle(bodyX, opensUpward ? retractEdge - visibleHeight : retractEdge - height + visibleHeight, width, height);
            bodyClip = Rectangle.Intersect(bodyBounds, new Rectangle(bodyX,
                opensUpward ? retractEdge - visibleHeight : retractEdge, width, visibleHeight));
            Rectangle content = SariaPanelSkin.ContentBounds(bodyBounds);
            viewport = new Rectangle(content.X + 2, content.Y + 2,
                Math.Max(0, content.Width - ScrollbarWidth - 8), Math.Max(0, content.Height - FooterHeight - 4));
            track = new Rectangle(content.Right - ScrollbarWidth - 2, viewport.Y, ScrollbarWidth, viewport.Height);
            int edgeHeight = Math.Min(ScrollEdgeHeight, viewport.Height / 2);
            topScrollEdge = new Rectangle(viewport.X, viewport.Top, viewport.Width, edgeHeight);
            bottomScrollEdge = new Rectangle(viewport.X, viewport.Bottom - edgeHeight, viewport.Width, edgeHeight);
            viewport.Y += edgeHeight;
            viewport.Height -= edgeHeight * 2;
            resizeGrip = new Rectangle(content.Right - 14, opensUpward ? content.Top : content.Bottom - 14, 14, 14);
            float max = MaxScroll;
            if (max > previousMaxScroll && scrollY >= previousMaxScroll - 1f)
            {
                scrollY = max;
                scrollMotion.Reset();
            }
            scrollY = Math.Clamp(scrollY, 0f, max);
            previousMaxScroll = max;
        }

        public override void Update(GameTime gameTime)
        {
            if (settings == null) return;
            float target = IsCollapsed ? 0f : 1f;
            float step = (float)Math.Min(0.05, gameTime.ElapsedGameTime.TotalSeconds) / 0.18f;
            openAmount = target > openAmount ? Math.Min(target, openAmount + step) : Math.Max(target, openAmount - step);
            PrepareLayout();
            scrollY = scrollMotion.Advance(scrollY, MaxScroll, gameTime);
        }

        public void ProcessMouseInput()
        {
            if (Main.hideUI) { CancelInteractions(); return; }
            Point mouse = Mouse;
            bool pressed = Main.mouseLeft && !leftWasDown;
            leftWasDown = Main.mouseLeft;
            if (!Main.mouseLeft) dragging = resizing = scrolling = false;

            if (dragging)
            {
                Rectangle desired = new Rectangle((int)(mouse.X - dragOffset.X), (int)(mouse.Y - dragOffset.Y),
                    HeaderBounds.Width, HeaderBounds.Height);
                Rectangle resolved = desired;
                if (SariaUISystem.TryGetMeterBarBounds(out Rectangle meterBounds))
                {
                    resolved = SariaPanelCollision.Move(HeaderBounds, desired, meterBounds, screenBounds);
                    SariaPanelCollisionDiagnostics.Record(true, true, desired, resolved, meterBounds);
                }
                settings.PanelX = resolved.X;
                settings.PanelY = resolved.Y;
                PrepareLayout();
            }
            if (resizing)
            {
                Vector2 delta = mouse.ToVector2() - resizeStartMouse;
                settings.PanelWidth = Math.Clamp(resizeStartSize.X + delta.X, 220f, Math.Max(220f, screenBounds.Width));
                settings.PanelHeight = Math.Clamp(resizeStartSize.Y + (resizeUpward ? -delta.Y : delta.Y), 130f,
                    Math.Max(130f, screenBounds.Height - HeaderHeight - HeaderGap));
                PrepareLayout();
            }
            if (scrolling) DragScrollbar(mouse.Y);
            string control = GetHoveredControl(mouse);
            if (control != hoveredControl && control != null && !Main.mouseLeft)
                SoundEngine.PlaySound(SoundID.MenuTick);
            hoveredControl = control;
            if (CapturesMouse)
            {
                Main.LocalPlayer.mouseInterface = true;
                PlayerInput.LockVanillaMouseScroll("SariaMod/SariaSentries");
                if (Main.mouseLeft) Main.mouseLeftRelease = false;
                if (Main.mouseRight) Main.mouseRightRelease = false;
            }

            if (bodyClip.Contains(mouse) && SariaPanelSkin.ContentBounds(bodyBounds).Contains(mouse)
                && openAmount >= 0.999f && !IsCollapsed && !scrolling && PlayerInput.ScrollWheelDelta != 0)
            {
                if (scrollMotion.ApplyWheel(scrollY, PlayerInput.ScrollWheelDelta, RowHeight, MaxScroll))
                    SoundEngine.PlaySound(SoundID.MenuTick);
            }
            if (!pressed) return;
            scrollMotion.Reset();

            if (SariaPanelSkin.ContentBounds(collapseBounds).Contains(mouse))
            {
                ToggleCollapsed();
                return;
            }
            if (SariaPanelSkin.ContentBounds(titleBounds).Contains(mouse))
            {
                dragging = true;
                SoundEngine.PlaySound(SoundID.MenuTick);
                dragOffset = mouse.ToVector2() - new Vector2(settings.PanelX, settings.PanelY);
                return;
            }
            if (!bodyClip.Contains(mouse) || openAmount < 0.999f || IsCollapsed) return;
            if (resizeGrip.Contains(mouse))
            {
                resizing = true;
                SoundEngine.PlaySound(SoundID.MenuTick);
                resizeStartMouse = mouse.ToVector2();
                resizeStartSize = new Vector2(width, height);
                resizeUpward = opensUpward;
                bindingId = null;
                return;
            }
            if (track.Contains(mouse) && MaxScroll > 0)
            {
                Rectangle thumb = GetThumb();
                scrollGrabOffset = thumb.Contains(mouse) ? mouse.Y - thumb.Y : thumb.Height * 0.5f;
                scrolling = true;
                SoundEngine.PlaySound(SoundID.MenuTick);
                DragScrollbar(mouse.Y);
                return;
            }
            if (!viewport.Contains(mouse)) return;
            int rowIndex = (int)((mouse.Y - viewport.Top + scrollY) / RowHeight);
            if (rowIndex < 0 || rowIndex >= SariaSentryUISystem.Entries.Count) return;
            Rectangle row = GetRow(rowIndex);
            var entry = SariaSentryUISystem.Entries[rowIndex];
            if (!SariaSentryUISystem.IsCurrent(entry)) return;
            if (SariaPanelSkin.ContentBounds(GetDismissButton(row)).Contains(mouse))
            {
                SariaSentryUISystem.Dismiss(entry);
                SoundEngine.PlaySound(SoundID.MenuClose);
                return;
            }
            if (SariaPanelSkin.ContentBounds(GetBindingButton(row)).Contains(mouse))
            {
                bindingId = entry.BindingId;
                waitForKeyRelease = Main.keyState.GetPressedKeys().Length != 0;
                SoundEngine.PlaySound(SoundID.MenuTick);
            }
        }

        private string GetHoveredControl(Point mouse)
        {
            if (SariaPanelSkin.ContentBounds(collapseBounds).Contains(mouse)) return "collapse";
            if (!bodyClip.Contains(mouse) || openAmount < 0.999f || IsCollapsed) return null;
            if (resizeGrip.Contains(mouse)) return "resize";
            if (track.Contains(mouse) && MaxScroll > 0f) return "scroll";
            if (!viewport.Contains(mouse)) return null;
            int index = (int)((mouse.Y - viewport.Top + scrollY) / RowHeight);
            if (index < 0 || index >= SariaSentryUISystem.Entries.Count) return null;
            var entry = SariaSentryUISystem.Entries[index];
            if (!SariaSentryUISystem.IsCurrent(entry)) return null;
            Rectangle row = GetRow(index);
            if (SariaPanelSkin.ContentBounds(GetDismissButton(row)).Contains(mouse)) return "dismiss:" + entry.SpawnOrder;
            if (SariaPanelSkin.ContentBounds(GetBindingButton(row)).Contains(mouse)) return "bind:" + entry.SpawnOrder;
            return null;
        }

        public void ProcessBindingInput(KeyboardState keyboard, KeyboardState previous)
        {
            if (bindingId == null) return;
            if (waitForKeyRelease)
            {
                waitForKeyRelease = keyboard.GetPressedKeys().Length != 0;
                return;
            }
            foreach (Keys key in keyboard.GetPressedKeys())
            {
                if (previous.IsKeyDown(key)) continue;
                if (key == Keys.Escape)
                {
                    bindingId = null;
                    SoundEngine.PlaySound(SoundID.MenuClose);
                    return;
                }
                if (key == Keys.Delete || key == Keys.Back)
                {
                    settings.SetBinding(bindingId, Keys.None);
                    bindingId = null;
                    SoundEngine.PlaySound(SoundID.MenuTick);
                    return;
                }
                if (!SariaSentryUISystem.CanBind(key)) continue;
                settings.SetBinding(bindingId, key);
                bindingId = null;
                SoundEngine.PlaySound(SoundID.MenuTick);
                return;
            }
        }

        private Rectangle GetRow(int index) => new Rectangle(viewport.X, viewport.Y + index * RowHeight - (int)scrollY,
            viewport.Width, RowHeight);
        private static Rectangle GetBindingButton(Rectangle row) => new Rectangle(row.Right - 70, row.Y + 4, 70, 36);
        private static Rectangle GetDismissButton(Rectangle row) => new Rectangle(row.Right - 108, row.Y + 4, 36, 36);

        private Rectangle GetThumb()
        {
            if (MaxScroll <= 0f || ContentHeight <= 0f) return track;
            int thumbHeight = Math.Min(track.Height, Math.Max(18, (int)(viewport.Height / ContentHeight * track.Height)));
            return new Rectangle(track.X, track.Y + (int)((track.Height - thumbHeight) * scrollY / MaxScroll), track.Width, thumbHeight);
        }

        private void DragScrollbar(int mouseY)
        {
            Rectangle thumb = GetThumb();
            float fraction = (mouseY - track.Y - scrollGrabOffset) / Math.Max(1f, track.Height - thumb.Height);
            scrollY = Math.Clamp(fraction * MaxScroll, 0f, MaxScroll);
            scrollMotion.Reset();
        }

        public override void Draw(SpriteBatch spriteBatch)
        {
            if (settings == null || Main.hideUI) return;
            PrepareLayout();
            Rectangle originalClip = spriteBatch.GraphicsDevice.ScissorRectangle;
            // Keep the body continuous behind both tabs and the gap between
            // them, while hiding any excess width beside the header.
            Rectangle exposedBody = Rectangle.Intersect(bodyClip, new Rectangle(
                bodyBounds.X, opensUpward ? bodyClip.Top : titleBounds.Bottom, width,
                Math.Max(0, opensUpward ? titleBounds.Top - bodyClip.Top : bodyClip.Bottom - titleBounds.Bottom)));
            DrawBody(spriteBatch, exposedBody, originalClip);
            Rectangle headerClip = Rectangle.Intersect(bodyClip, Rectangle.Union(titleBounds, collapseBounds));
            DrawBody(spriteBatch, headerClip, originalClip);
            SariaSentryUiDiagnostics.RecordSlideClip(headerClip, titleBounds.Right, collapseBounds.Left, IsCollapsed, openAmount);

            SariaPanelSkin.Draw(spriteBatch, titleBounds, Color.White);
            DrawTitle(spriteBatch);
            DrawButton(spriteBatch, collapseBounds, IsCollapsed ? "+" : "-", 0.7f);
            if (SariaPanelSkin.ContentBounds(collapseBounds).Contains(Mouse))
                Main.hoverItemName = IsCollapsed ? "Expand Saria Sentries" : "Collapse Saria Sentries";
        }

        private void DrawBody(SpriteBatch spriteBatch, Rectangle clip, Rectangle originalClip)
        {
            if (clip.Height > 0 && BeginClip(spriteBatch, clip, originalClip))
            {
                SariaPanelSkin.Draw(spriteBatch, bodyBounds, Color.White);
                RestoreBatch(spriteBatch, originalClip);
                Rectangle contentClip = Rectangle.Intersect(SariaPanelSkin.ContentBounds(bodyBounds), clip);
                if (BeginClip(spriteBatch, contentClip, originalClip))
                {
                    DrawFooter(spriteBatch);
                    DrawScrollbar(spriteBatch);
                    DrawScrollEdge(spriteBatch, topScrollEdge, true, scrollY > 0f);
                    DrawScrollEdge(spriteBatch, bottomScrollEdge, false, scrollY < MaxScroll);
                    RestoreBatch(spriteBatch, originalClip);
                }
                Rectangle listClip = Rectangle.Intersect(viewport, clip);
                if (BeginClip(spriteBatch, listClip, originalClip))
                {
                    DrawRows(spriteBatch);
                    RestoreBatch(spriteBatch, originalClip);
                }
            }

        }

        private void DrawRows(SpriteBatch spriteBatch)
        {
            if (SariaSentryUISystem.Entries.Count == 0)
            {
                DrawText(spriteBatch, "No active sentries", new Rectangle(viewport.X, viewport.Y + 10, viewport.Width, 20), MutedColor, 0.62f);
                return;
            }
            int first = Math.Max(0, (int)(scrollY / RowHeight));
            int end = Math.Min(SariaSentryUISystem.Entries.Count, (int)Math.Ceiling((scrollY + viewport.Height) / RowHeight));
            for (int i = first; i < end; i++)
            {
                var entry = SariaSentryUISystem.Entries[i];
                if (!SariaSentryUISystem.IsCurrent(entry)) continue;
                Rectangle row = GetRow(i);
                Rectangle icon = new Rectangle(row.X, row.Y + 4, 36, 36);
                DrawIcon(spriteBatch, entry, icon);
                Rectangle dismiss = GetDismissButton(row), binding = GetBindingButton(row);
                int position = i + 1;
                Rectangle positionBounds = new Rectangle(icon.Right + 5, row.Y + 9, Math.Max(0, dismiss.Left - icon.Right - 7), 26);
                DrawText(spriteBatch, position.ToString(), positionBounds, TextColor, 0.75f);
                DrawButton(spriteBatch, dismiss, "X", 0.55f);
                Keys key = settings.GetBinding(entry.BindingId);
                DrawButton(spriteBatch, binding, bindingId == entry.BindingId ? "..." : key == Keys.None ? "" : KeyLabel(key), 0.55f);
                spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(row.X, row.Bottom - 1, row.Width, 1), new Color(142, 112, 105, 110));
                Point mouse = Mouse;
                if (openAmount < 0.999f || IsCollapsed
                    || !viewport.Contains(mouse) || !bodyClip.Contains(mouse) || !row.Contains(mouse)) continue;
                if (SariaPanelSkin.ContentBounds(dismiss).Contains(mouse))
                {
                    Main.hoverItemName = string.Empty;
                    SariaSentryTooltip.Show(entry, "Dismiss this ");
                }
                else if (SariaPanelSkin.ContentBounds(binding).Contains(mouse))
                    Main.hoverItemName = bindingId == entry.BindingId
                        ? "Press a key. Escape cancels. Delete clears."
                        : "Set a shortcut to dismiss all " + entry.Definition.DisplayName + " sentries. Current: " + (key == Keys.None ? "unbound" : key.ToString());
                else
                {
                    Main.hoverItemName = string.Empty;
                    SariaSentryTooltip.Show(entry);
                }
            }
        }

        private static string KeyLabel(Keys key)
        {
            string name = key.ToString();
            if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1])) return name.Substring(1);
            if (name.StartsWith("NumPad", StringComparison.Ordinal)) return "Num " + name.Substring(6);
            return key switch
            {
                Keys.OemTilde => "~", Keys.OemPlus => "+", Keys.OemMinus => "-",
                Keys.OemComma => ",", Keys.OemPeriod => ".", Keys.OemQuestion => "/",
                Keys.OemSemicolon => ";", Keys.OemQuotes => "'", Keys.OemOpenBrackets => "[",
                Keys.OemCloseBrackets => "]", Keys.OemPipe => "\\",
                Keys.PageUp => "PgUp", Keys.PageDown => "PgDn", Keys.Insert => "Ins",
                _ => name,
            };
        }

        internal static float GetTitleScale(Vector2 measured, Rectangle bounds)
        {
            Rectangle content = SariaSentryTitleLayout.ContentBounds(bounds);
            return Math.Min(1.15f, Math.Min(content.Width / Math.Max(1f, measured.X),
                content.Height / Math.Max(1f, measured.Y)));
        }

        private void DrawTitle(SpriteBatch spriteBatch)
        {
            const string title = "Saria Sentries";
            var font = FontAssets.MouseText.Value;
            Rectangle lettering = SariaSentryTitleLayout.MeasureVisibleBounds(font, title);
            Rectangle content = SariaSentryTitleLayout.ContentBounds(titleBounds);
            float scale = GetTitleScale(lettering.Size(), titleBounds);
            Vector2 position = new Vector2(content.X + content.Width * 0.5f, content.Y + content.Height * 0.5f);
            Vector2 origin = new Vector2(lettering.X + lettering.Width * 0.5f, lettering.Y + lettering.Height * 0.5f);
            spriteBatch.DrawString(font, title, position, TitleColor, 0f, origin, scale, SpriteEffects.None, 0f);
            SariaSentryUiDiagnostics.RecordTitle(titleBounds, content, lettering, scale, position, TitleColor);
        }

        private static void DrawIcon(SpriteBatch spriteBatch, SariaSentryUISystem.Entry entry, Rectangle bounds)
        {
            if (SariaSentryPreview.TryDraw(spriteBatch, entry.Projectile, bounds, ClipRasterizer)) return;

            string path = entry.Definition.IconTexture ?? entry.Projectile.ModProjectile.Texture;
            Texture2D texture = ModContent.Request<Texture2D>(path).Value;
            int frames = entry.Definition.IconTexture != null ? entry.Definition.IconFrames : Math.Max(1, Main.projFrames[entry.Projectile.type]);
            int frameHeight = Math.Max(1, texture.Height / frames);
            int frame = entry.Definition.IconTexture != null ? (int)(Main.GameUpdateCount / 6 % (ulong)frames) : Math.Clamp(entry.Projectile.frame, 0, frames - 1);
            Rectangle source = new Rectangle(0, frame * frameHeight, texture.Width, frameHeight);
            float scale = Math.Min(bounds.Width / (float)source.Width, bounds.Height / (float)source.Height);
            spriteBatch.Draw(texture, bounds.Center.ToVector2(), source, Color.White, 0f, source.Size() * 0.5f, scale, SpriteEffects.None, 0f);
        }

        private void DrawFooter(SpriteBatch spriteBatch)
        {
            Rectangle content = SariaPanelSkin.ContentBounds(bodyBounds);
            string label = IsBindingKey ? "Press key / Esc / Delete" : width + " x " + height;
            DrawText(spriteBatch, label, new Rectangle(content.X + 2, content.Bottom - 20, Math.Max(1, content.Width - 24), 18), MutedColor, 0.5f);
            for (int i = 0; i < 3; i++)
                spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(resizeGrip.Right - 3 - i * 4, resizeGrip.Bottom - 3 - i * 4, 3, 3), TextColor);
            if (openAmount >= 0.999f && !IsCollapsed && bodyClip.Contains(Mouse) && resizeGrip.Contains(Mouse))
                Main.hoverItemName = "Drag to resize";
        }

        private void DrawScrollbar(SpriteBatch spriteBatch)
        {
            if (track.Width <= 0 || track.Height <= 0) return;
            spriteBatch.Draw(TextureAssets.MagicPixel.Value, track, new Color(44, 29, 34));
            spriteBatch.Draw(TextureAssets.MagicPixel.Value, GetThumb(), MaxScroll <= 0f ? new Color(105, 81, 76) : new Color(190, 169, 142));
        }

        private void DrawScrollEdge(SpriteBatch spriteBatch, Rectangle bounds, bool upward, bool canScroll)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Color color = canScroll ? new Color(190, 169, 142) : new Color(105, 81, 76);
            spriteBatch.Draw(pixel, bounds, new Color(44, 29, 34));
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, upward ? bounds.Bottom - 1 : bounds.Top, bounds.Width, 1), color);
            if (MaxScroll <= 0f || bounds.Height < 6) return;
            for (int i = 0; i < 3; i++)
            {
                int y = bounds.Center.Y + (upward ? i - 1 : 1 - i);
                spriteBatch.Draw(pixel, new Rectangle(bounds.Center.X - i, y, i * 2 + 1, 1), color);
            }
        }

        private void DrawButton(SpriteBatch spriteBatch, Rectangle bounds, string text, float scale)
        {
            Rectangle content = SariaPanelSkin.ContentBounds(bounds);
            SariaPanelSkin.Draw(spriteBatch, bounds, content.Contains(Mouse) ? HoverColor : Color.White);
            DrawText(spriteBatch, text, content, TextColor, scale);
        }

        private static void DrawText(SpriteBatch spriteBatch, string text, Rectangle bounds, Color color, float scale)
        {
            bounds.Inflate(-1, -1);
            if (bounds.Width <= 0 || bounds.Height <= 0 || string.IsNullOrEmpty(text)) return;
            Vector2 size = FontAssets.MouseText.Value.MeasureString(text);
            scale = Math.Min(scale, Math.Min(bounds.Width / Math.Max(1f, size.X), bounds.Height / Math.Max(1f, size.Y)));
            Utils.DrawBorderString(spriteBatch, text, bounds.Center.ToVector2(), color, scale, 0.5f, 0.5f);
        }

        private static bool BeginClip(SpriteBatch spriteBatch, Rectangle uiClip, Rectangle previous)
        {
            Vector2 topLeft = Vector2.Transform(uiClip.TopLeft(), Main.UIScaleMatrix);
            Vector2 bottomRight = Vector2.Transform(uiClip.BottomRight(), Main.UIScaleMatrix);
            Rectangle clip = new Rectangle((int)Math.Floor(topLeft.X), (int)Math.Floor(topLeft.Y),
                Math.Max(0, (int)Math.Ceiling(bottomRight.X) - (int)Math.Floor(topLeft.X)),
                Math.Max(0, (int)Math.Ceiling(bottomRight.Y) - (int)Math.Floor(topLeft.Y)));
            clip = Rectangle.Intersect(clip, spriteBatch.GraphicsDevice.Viewport.Bounds);
            if (previous.Width > 0 && previous.Height > 0) clip = Rectangle.Intersect(clip, previous);
            if (clip.Width <= 0 || clip.Height <= 0) return false;
            spriteBatch.End();
            spriteBatch.GraphicsDevice.ScissorRectangle = clip;
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                null, ClipRasterizer, null, Main.UIScaleMatrix);
            return true;
        }

        private static void RestoreBatch(SpriteBatch spriteBatch, Rectangle previous)
        {
            spriteBatch.End();
            spriteBatch.GraphicsDevice.ScissorRectangle = previous;
            spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                null, null, null, Main.UIScaleMatrix);
        }
    }
}
