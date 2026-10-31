using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;
using SariaMod.UI;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod
{
    public sealed class SariaSentryPlayer : ModPlayer
    {
        public float PanelX = 24f;
        public float PanelY = 210f;
        public float PanelWidth = 280f;
        public float PanelHeight = 280f;
        public bool Collapsed;
        private Dictionary<string, Keys> bindings = new(StringComparer.Ordinal);

        public override void Initialize()
        {
            PanelX = 24f;
            PanelY = 210f;
            PanelWidth = PanelHeight = 280f;
            Collapsed = false;
            bindings = new Dictionary<string, Keys>(StringComparer.Ordinal);
        }

        public Keys GetBinding(string sentryId) => bindings.TryGetValue(sentryId, out Keys key) ? key : Keys.None;

        public void SetBinding(string sentryId, Keys key)
        {
            if (key == Keys.None)
                bindings.Remove(sentryId);
            else
                bindings[sentryId] = key;
        }

        public override void SaveData(TagCompound tag)
        {
            tag["PanelX"] = PanelX;
            tag["PanelY"] = PanelY;
            tag["PanelWidth"] = PanelWidth;
            tag["PanelHeight"] = PanelHeight;
            tag["Collapsed"] = Collapsed;
            var savedBindings = new List<TagCompound>();
            foreach (var binding in bindings)
                savedBindings.Add(new TagCompound { ["Sentry"] = binding.Key, ["Key"] = binding.Value.ToString() });
            tag["Bindings"] = savedBindings;
        }

        public override void LoadData(TagCompound tag)
        {
            PanelX = ReadFinite(tag, "PanelX", 24f);
            PanelY = ReadFinite(tag, "PanelY", 210f);
            PanelWidth = Math.Clamp(ReadFinite(tag, "PanelWidth", 280f), 220f, 2000f);
            PanelHeight = Math.Clamp(ReadFinite(tag, "PanelHeight", 280f), 130f, 2000f);
            Collapsed = tag.GetBool("Collapsed");
            bindings.Clear();
            if (!tag.ContainsKey("Bindings")) return;
            foreach (TagCompound entry in tag.GetList<TagCompound>("Bindings"))
            {
                string sentryId = entry.GetString("Sentry");
                if (!string.IsNullOrWhiteSpace(sentryId)
                    && Enum.TryParse(entry.GetString("Key"), out Keys key)
                    && Enum.IsDefined(typeof(Keys), key) && SariaSentryUISystem.CanBind(key))
                    bindings[sentryId] = key;
            }
        }

        private static float ReadFinite(TagCompound tag, string name, float fallback)
        {
            float value = tag.ContainsKey(name) ? tag.GetFloat(name) : fallback;
            return float.IsFinite(value) ? value : fallback;
        }

        public override void SetControls()
        {
            if (Main.myPlayer != Player.whoAmI) return;
            if (SariaSentryUISystem.BlocksMouse)
            {
                Player.mouseInterface = true;
                Player.controlUseItem = false;
                Player.controlUseTile = false;
                Player.channel = false;
            }
            if (SariaSentryUISystem.BlocksKeyboard)
            {
                Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
                Player.controlJump = Player.controlHook = Player.controlMount = false;
                Player.controlInv = Player.controlThrow = Player.controlQuickHeal = Player.controlQuickMana = false;
                Player.controlUseItem = Player.controlUseTile = Player.channel = false;
            }
        }
    }
}
