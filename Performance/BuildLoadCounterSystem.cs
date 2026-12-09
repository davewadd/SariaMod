using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.ModLoader.Core;

namespace SariaMod.Performance
{
    internal sealed class BuildLoadCounterSystem : ModSystem
    {
        public override void Load()
        {
            if (Main.dedServ)
                return;

            BuildLoadCounter.Initialize(Mod);
            On.Terraria.Main.UpdateMenu += Hook_UpdateMenu;
            IL.Terraria.Main.DrawMenu += DrawCounterBeforeCursor;
            BuildLoadCounter.LogMenuHooksRegistered();
        }

        public override void Unload()
        {
            if (!Main.dedServ)
            {
                On.Terraria.Main.UpdateMenu -= Hook_UpdateMenu;
                IL.Terraria.Main.DrawMenu -= DrawCounterBeforeCursor;
            }

            BuildLoadCounter.Unload();
        }

        private static void Hook_UpdateMenu(On.Terraria.Main.orig_UpdateMenu orig)
        {
            orig();

            if (!Main.dedServ && Main.gameMenu)
                BuildLoadCounter.UpdateTitleScreen();
        }

        // Main.DrawMenu ends by drawing the mouse cursor, and PostDrawMenu runs
        // after that, so drawing there covered the cursor. Drawing just before
        // DrawThickCursor keeps the counter under the cursor like the rest of
        // the menu.
        private static void DrawCounterBeforeCursor(ILContext il)
        {
            ILCursor cursor = new ILCursor(il);
            cursor.GotoNext(
                MoveType.AfterLabel,
                instruction => instruction.MatchLdcI4(0),
                instruction => instruction.MatchCall<Main>("DrawThickCursor"));
            cursor.EmitDelegate<Action>(DrawMenuCounter);
        }

        private static void DrawMenuCounter()
        {
            if (Main.dedServ || !Main.gameMenu)
                return;

            SpriteBatch spriteBatch = Main.spriteBatch;
            spriteBatch.End();
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                SamplerState.PointClamp,
                DepthStencilState.None,
                RasterizerState.CullNone,
                null,
                Matrix.Identity);

            BuildLoadCounter.DrawMainMenuCounter(spriteBatch);
            spriteBatch.End();

            // Restore the batch DrawMenu began for the cursor.
            spriteBatch.Begin(
                SpriteSortMode.Deferred,
                BlendState.AlphaBlend,
                Main.SamplerStateForCursor,
                DepthStencilState.None,
                RasterizerState.CullCounterClockwise,
                null,
                Main.UIScaleMatrix);
        }
    }

    /// <summary>
    /// Displays a small launch counter on every title-screen menu.
    ///
    /// The counter is persisted against a fingerprint of the loaded SariaMod
    /// build: the hash tModLoader stores in the .tmod for everything packed
    /// into it (code, sprites, sounds and text). A changed loaded build starts
    /// at 1; loading the same build again increments the previous value. The
    /// one-second delay prevents a partial or still-transitioning menu from
    /// being recorded as a successful load.
    /// </summary>
    internal static class BuildLoadCounter
    {
        private const double MenuReadyDelaySeconds = 1d;
        private const string CounterFileName = "saria-build-counter.txt";
        private const long MaximumCounterFileBytes = 4096L;
        private const float CounterScale = 1.5f;
        private const float CounterInset = 16f;
        private const float CounterMinimumInset = 8f;
        private const float CounterHorizontalPadding = 14f;
        private const float CounterVerticalPadding = 10f;
        private const int CounterBorderThickness = 2;

        private static bool _menuSessionStarted;
        private static bool _launchRecorded;
        private static bool _titleUpdateObserved;
        private static bool _menuDrawObserved;
        private static bool _hasBoxPosition;
        private static bool _positionDirty;
        private static bool _dragging;
        private static bool _dragDiagnosticsLogged;
        private static bool _leftMouseWasDown;
        private static long _menuStartTimestamp;
        private static int _displayedCount;
        private static Vector2 _boxPosition;
        private static Vector2 _dragOffset;
        private static string _fingerprint = string.Empty;
        private static string _shortFingerprint = string.Empty;

        internal static void Initialize(Mod mod)
        {
            ResetSessionState();
            _fingerprint = BuildFingerprint.Compute(mod);
            _shortFingerprint = GetShortFingerprint(_fingerprint);
            TryLoadSavedPosition();
            LogOnce("BuildCounter", "Counter system loaded; waiting for a title-screen update.");
        }

        internal static void Unload()
        {
            if (_positionDirty)
                TryWriteSavedPosition();

            ResetSessionState();
        }

        internal static void LogMenuHooksRegistered()
        {
            global::SariaMod.Diagnostics.SariaDebug.LogSilent(
                "BuildCounter",
                "Direct vanilla title-menu hooks registered.");
        }

        internal static void UpdateTitleScreen()
        {
            if (Main.dedServ || !Main.gameMenu)
                return;

            HandleCounterDrag();

            if (_positionDirty && !_dragging)
                TryWriteSavedPosition();

            if (_launchRecorded)
                return;

            if (!_menuSessionStarted)
            {
                _menuSessionStarted = true;
                _menuStartTimestamp = Stopwatch.GetTimestamp();
                _displayedCount = 0;
                LogOnce("BuildCounter", "Title-screen update observed; one-second counter delay started.");
            }

            double elapsedSeconds = (Stopwatch.GetTimestamp() - _menuStartTimestamp)
                / (double)Stopwatch.Frequency;
            if (elapsedSeconds < MenuReadyDelaySeconds)
                return;

            RecordLaunch();
        }

        internal static void DrawMainMenuCounter(SpriteBatch spriteBatch)
        {
            if (Main.dedServ || !Main.gameMenu)
                return;

            LogOnce("BuildCounter", "Title-menu draw observed.");
            string text = BuildCounterText();

            Rectangle box = GetCounterBox(text);

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            spriteBatch.Draw(pixel, box, new Color(128, 0, 0, 235));
            DrawBoxBorder(
                spriteBatch,
                box,
                new Color(255, 112, 112, 255),
                CounterBorderThickness);

            Utils.DrawBorderString(
                spriteBatch,
                text,
                new Vector2(
                    box.X + CounterHorizontalPadding,
                    box.Y + CounterVerticalPadding),
                Color.White,
                CounterScale);
        }

        private static void HandleCounterDrag()
        {
            Rectangle box = GetCounterBox(BuildCounterText());
            Point mouse = new Point(PlayerInput.MouseX, PlayerInput.MouseY);
            bool pressed = Main.mouseLeft && !_leftMouseWasDown;
            _leftMouseWasDown = Main.mouseLeft;

            if (!_dragging && pressed && box.Contains(mouse))
            {
                _dragging = true;
                _dragOffset = new Vector2(
                    mouse.X - box.X,
                    mouse.Y - box.Y);
                Main.mouseLeftRelease = false;

                if (!_dragDiagnosticsLogged)
                {
                    _dragDiagnosticsLogged = true;
                    global::SariaMod.Diagnostics.SariaDebug.LogSilent(
                        "BuildCounter",
                        "Drag started; rawMouse="
                            + mouse.X.ToString(CultureInfo.InvariantCulture)
                            + ","
                            + mouse.Y.ToString(CultureInfo.InvariantCulture)
                            + "; mainMouse="
                            + Main.mouseX.ToString(CultureInfo.InvariantCulture)
                            + ","
                            + Main.mouseY.ToString(CultureInfo.InvariantCulture)
                            + "; box="
                            + box.X.ToString(CultureInfo.InvariantCulture)
                            + ","
                            + box.Y.ToString(CultureInfo.InvariantCulture)
                            + ","
                            + box.Width.ToString(CultureInfo.InvariantCulture)
                            + ","
                            + box.Height.ToString(CultureInfo.InvariantCulture)
                            + ".");
                }
            }

            if (!_dragging)
                return;

            if (!Main.mouseLeft)
            {
                _dragging = false;
                TryWriteSavedPosition();
                return;
            }

            _boxPosition = new Vector2(
                mouse.X - _dragOffset.X,
                mouse.Y - _dragOffset.Y);
            _positionDirty = true;
            GetCounterBox(BuildCounterText());
        }

        private static Rectangle GetCounterBox(string text)
        {
            Vector2 textSize = FontAssets.MouseText.Value.MeasureString(text) * CounterScale;
            float boxWidth = textSize.X + CounterHorizontalPadding * 2f;
            float boxHeight = textSize.Y + CounterVerticalPadding * 2f;
            float minBoxX = CounterMinimumInset;
            float minBoxY = CounterMinimumInset;
            float maxBoxX = Math.Max(minBoxX, Main.screenWidth - CounterMinimumInset - boxWidth);
            float maxBoxY = Math.Max(minBoxY, Main.screenHeight - CounterMinimumInset - boxHeight);

            if (!_hasBoxPosition)
            {
                _boxPosition = new Vector2(
                    Main.screenWidth - CounterInset - boxWidth,
                    (Main.screenHeight - boxHeight) * 0.5f);
                _hasBoxPosition = true;
            }

            Vector2 clampedPosition = new Vector2(
                MathHelper.Clamp(_boxPosition.X, minBoxX, maxBoxX),
                MathHelper.Clamp(_boxPosition.Y, minBoxY, maxBoxY));
            if (clampedPosition != _boxPosition)
            {
                _boxPosition = clampedPosition;
                _positionDirty = true;
            }

            return new Rectangle(
                (int)Math.Round(_boxPosition.X),
                (int)Math.Round(_boxPosition.Y),
                (int)Math.Ceiling(boxWidth),
                (int)Math.Ceiling(boxHeight));
        }

        private static string BuildCounterText()
        {
            return "Saria build: " + _displayedCount.ToString(CultureInfo.InvariantCulture);
        }

        private static void DrawBoxBorder(
            SpriteBatch spriteBatch,
            Rectangle box,
            Color borderColor,
            int thickness)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            spriteBatch.Draw(pixel, new Rectangle(box.X, box.Y, box.Width, thickness), borderColor);
            spriteBatch.Draw(
                pixel,
                new Rectangle(box.X, box.Bottom - thickness, box.Width, thickness),
                borderColor);
            spriteBatch.Draw(
                pixel,
                new Rectangle(box.X, box.Y + thickness, thickness, Math.Max(0, box.Height - thickness * 2)),
                borderColor);
            spriteBatch.Draw(
                pixel,
                new Rectangle(box.Right - thickness, box.Y + thickness, thickness, Math.Max(0, box.Height - thickness * 2)),
                borderColor);
        }

        private static void RecordLaunch()
        {
            bool persisted = TryReadAndWriteCounter(out int previousCount, out bool sameLoadedCode);
            _displayedCount = persisted && sameLoadedCode ? Math.Max(0, previousCount) + 1 : 1;
            _launchRecorded = true;

            string persistenceStatus = persisted ? "persisted" : "not persisted";
            global::SariaMod.Diagnostics.SariaDebug.LogSilent(
                "BuildCounter",
                "Loaded build " + _shortFingerprint
                    + "; previous=" + (persisted ? previousCount.ToString(CultureInfo.InvariantCulture) : "unavailable")
                    + "; sameCode=" + sameLoadedCode
                    + "; count=" + _displayedCount.ToString(CultureInfo.InvariantCulture)
                    + "; " + persistenceStatus + ".");
        }

        private static bool TryReadAndWriteCounter(out int previousCount, out bool sameLoadedCode)
        {
            previousCount = 0;
            sameLoadedCode = false;

            string path = GetCounterPath();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using FileStream stream = new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.Read);

                stream.Position = 0;
                string existingText;
                if (stream.Length > MaximumCounterFileBytes)
                {
                    existingText = string.Empty;
                }
                else
                {
                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true, 1024, true))
                        existingText = reader.ReadToEnd();
                }

                string previousFingerprint = string.Empty;
                ParseCounter(
                    existingText,
                    out previousFingerprint,
                    out previousCount,
                    out float savedPositionX,
                    out float savedPositionY);
                if (!_hasBoxPosition && float.IsFinite(savedPositionX) && float.IsFinite(savedPositionY))
                {
                    _boxPosition = new Vector2(savedPositionX, savedPositionY);
                    _hasBoxPosition = true;
                }
                sameLoadedCode = string.Equals(
                    previousFingerprint,
                    _fingerprint,
                    StringComparison.Ordinal);

                int recordedCount = sameLoadedCode ? Math.Max(0, previousCount) + 1 : 1;
                stream.SetLength(0);
                stream.Position = 0;
                using (StreamWriter writer = new StreamWriter(
                    stream,
                    new UTF8Encoding(false),
                    1024,
                    true))
                {
                    writer.Write("fingerprint=");
                    writer.WriteLine(_fingerprint);
                    writer.Write("count=");
                    writer.WriteLine(recordedCount.ToString(CultureInfo.InvariantCulture));
                    WriteSavedPosition(writer);
                    writer.Flush();
                }

                return true;
            }
            catch (Exception exception)
            {
                global::SariaMod.Diagnostics.SariaDebug.LogSilent(
                    "BuildCounter",
                    "Could not lock or read the counter file: "
                        + exception.GetType().Name + ": " + exception.Message);
                return false;
            }
        }

        private static void TryLoadSavedPosition()
        {
            try
            {
                string path = GetCounterPath();
                if (!File.Exists(path))
                    return;

                ParseCounter(
                    ReadCounterText(path),
                    out _,
                    out _,
                    out float savedPositionX,
                    out float savedPositionY);
                if (float.IsFinite(savedPositionX) && float.IsFinite(savedPositionY))
                {
                    _boxPosition = new Vector2(savedPositionX, savedPositionY);
                    _hasBoxPosition = true;
                }
            }
            catch (Exception exception)
            {
                global::SariaMod.Diagnostics.SariaDebug.LogSilent(
                    "BuildCounter",
                    "Could not load the saved counter position: "
                        + exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static void TryWriteSavedPosition()
        {
            if (!_hasBoxPosition)
                return;

            string path = GetCounterPath();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string existingText = File.Exists(path) ? ReadCounterText(path) : string.Empty;
                ParseCounter(
                    existingText,
                    out string previousFingerprint,
                    out int previousCount,
                    out _,
                    out _);
                if (string.IsNullOrEmpty(previousFingerprint))
                    previousFingerprint = _fingerprint;

                using FileStream stream = new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.Read);
                stream.SetLength(0);
                stream.Position = 0;
                using StreamWriter writer = new StreamWriter(
                    stream,
                    new UTF8Encoding(false),
                    1024,
                    true);
                writer.Write("fingerprint=");
                writer.WriteLine(previousFingerprint);
                writer.Write("count=");
                writer.WriteLine(previousCount.ToString(CultureInfo.InvariantCulture));
                WriteSavedPosition(writer);
                writer.Flush();
                _positionDirty = false;
            }
            catch (Exception exception)
            {
                global::SariaMod.Diagnostics.SariaDebug.LogSilent(
                    "BuildCounter",
                    "Could not save the counter position: "
                        + exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static void WriteSavedPosition(StreamWriter writer)
        {
            if (!_hasBoxPosition)
                return;

            writer.Write("positionX=");
            writer.WriteLine(_boxPosition.X.ToString("R", CultureInfo.InvariantCulture));
            writer.Write("positionY=");
            writer.WriteLine(_boxPosition.Y.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void ParseCounter(
            string text,
            out string fingerprint,
            out int count,
            out float positionX,
            out float positionY)
        {
            fingerprint = string.Empty;
            count = 0;
            positionX = float.NaN;
            positionY = float.NaN;

            foreach (string line in (text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int separator = line.IndexOf('=');
                if (separator <= 0)
                    continue;

                string key = line.Substring(0, separator).Trim();
                string value = line.Substring(separator + 1).Trim();
                if (key.Equals("fingerprint", StringComparison.OrdinalIgnoreCase))
                    fingerprint = value;
                else if (key.Equals("count", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out count);
                else if (key.Equals("positionX", StringComparison.OrdinalIgnoreCase))
                    float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out positionX);
                else if (key.Equals("positionY", StringComparison.OrdinalIgnoreCase))
                    float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out positionY);
            }
        }

        private static string GetCounterPath()
        {
            string saveRoot = !string.IsNullOrWhiteSpace(Main.SavePath)
                ? Main.SavePath
                : AppContext.BaseDirectory;
            return Path.Combine(saveRoot, "SariaModLogs", CounterFileName);
        }

        private static string ReadCounterText(string path)
        {
            using FileStream stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            if (stream.Length > MaximumCounterFileBytes)
                return string.Empty;

            using StreamReader reader = new StreamReader(
                stream,
                Encoding.UTF8,
                true,
                1024,
                true);
            return reader.ReadToEnd();
        }

        private static string GetShortFingerprint(string fingerprint)
        {
            if (string.IsNullOrEmpty(fingerprint))
                return "unknown";
            return fingerprint.Length <= 8 ? fingerprint : fingerprint.Substring(0, 8);
        }

        private static void LogOnce(string tag, string message)
        {
            if (tag == "BuildCounter" && message.Contains("Title-menu draw observed.", StringComparison.Ordinal))
            {
                if (_menuDrawObserved)
                    return;
                _menuDrawObserved = true;
            }
            else if (tag == "BuildCounter" && message.Contains("Title-screen update observed.", StringComparison.Ordinal))
            {
                if (_titleUpdateObserved)
                    return;
                _titleUpdateObserved = true;
            }

            global::SariaMod.Diagnostics.SariaDebug.LogSilent(tag, message);
        }

        private static void ResetSessionState()
        {
            _menuSessionStarted = false;
            _launchRecorded = false;
            _titleUpdateObserved = false;
            _menuDrawObserved = false;
            _hasBoxPosition = false;
            _positionDirty = false;
            _dragging = false;
            _dragDiagnosticsLogged = false;
            _leftMouseWasDown = false;
            _menuStartTimestamp = 0L;
            _displayedCount = 0;
            _boxPosition = Vector2.Zero;
            _dragOffset = Vector2.Zero;
            _fingerprint = string.Empty;
            _shortFingerprint = string.Empty;
        }
    }

    internal static class BuildFingerprint
    {
        /// <summary>
        /// Uses the hash tModLoader wrote into the .tmod header when the mod was
        /// built. It covers every packed file, so a sprite or sound change counts
        /// as a new build just like a code change. Rebuilding without changes
        /// packs the same bytes and keeps the same hash.
        /// </summary>
        public static string Compute(Mod mod)
        {
            try
            {
                PropertyInfo fileProperty = typeof(Mod).GetProperty(
                    "File",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fileProperty?.GetValue(mod) is TmodFile file
                    && file.Hash != null
                    && file.Hash.Length > 0)
                {
                    return "tmod-" + Convert.ToHexString(file.Hash).ToLowerInvariant();
                }
            }
            catch
            {
            }

            return Compute(mod.Code ?? typeof(global::SariaMod.SariaMod).Assembly);
        }

        public static string Compute(Assembly assembly)
        {
            try
            {
                return "il-" + ComputeStableIlFingerprint(assembly);
            }
            catch
            {
                try
                {
                    string location = assembly.Location;
                    if (!string.IsNullOrEmpty(location) && File.Exists(location))
                        return "dll-" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(location))).ToLowerInvariant();
                }
                catch
                {
                }

                return "mvid-" + assembly.ManifestModule.ModuleVersionId.ToString("N");
            }
        }

        private static string ComputeStableIlFingerprint(Assembly assembly)
        {
            using SHA256 sha256 = SHA256.Create();

            void Add(string value)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
                sha256.TransformBlock(bytes, 0, bytes.Length, bytes, 0);
                byte[] separator = new byte[] { 0 };
                sha256.TransformBlock(separator, 0, separator.Length, separator, 0);
            }

            void AddBytes(byte[] bytes)
            {
                byte[] value = bytes ?? Array.Empty<byte>();
                sha256.TransformBlock(value, 0, value.Length, value, 0);
                byte[] separator = new byte[] { 0 };
                sha256.TransformBlock(separator, 0, separator.Length, separator, 0);
            }

            Add("SariaMod code fingerprint v1");
            Type[] types = assembly.GetTypes()
                .OrderBy(type => type.FullName ?? type.Name, StringComparer.Ordinal)
                .ToArray();

            foreach (Type type in types)
            {
                Add("type");
                Add(type.FullName ?? type.Name);
                Add(type.Attributes.ToString());
                Add(GetTypeName(type.BaseType));

                foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .OrderBy(field => field.Name, StringComparer.Ordinal))
                {
                    Add("field");
                    Add(field.Name);
                    Add(GetTypeName(field.FieldType));
                    Add(field.Attributes.ToString());
                    if (field.IsLiteral)
                        Add(Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture));
                }

                foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    Add("property");
                    Add(property.Name);
                    Add(GetTypeName(property.PropertyType));
                    Add(property.Attributes.ToString());
                }

                foreach (EventInfo eventInfo in type.GetEvents(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .OrderBy(eventInfo => eventInfo.Name, StringComparer.Ordinal))
                {
                    Add("event");
                    Add(eventInfo.Name);
                    Add(GetTypeName(eventInfo.EventHandlerType));
                    Add(eventInfo.Attributes.ToString());
                }

                IEnumerable<MethodBase> methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Cast<MethodBase>()
                    .Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic
                        | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    .OrderBy(method => GetMethodSignature(method), StringComparer.Ordinal);

                foreach (MethodBase method in methods)
                {
                    Add("method");
                    Add(GetMethodSignature(method));
                    Add(method.Attributes.ToString());
                    MethodBody body = method.GetMethodBody();
                    if (body == null)
                    {
                        Add("no-body");
                        continue;
                    }

                    Add(body.InitLocals ? "init-locals" : "no-init-locals");
                    foreach (LocalVariableInfo local in body.LocalVariables)
                        Add(GetTypeName(local.LocalType) + ":" + local.IsPinned);
                    foreach (ExceptionHandlingClause clause in body.ExceptionHandlingClauses)
                    {
                        Add(clause.Flags.ToString());
                        Add(clause.TryOffset.ToString(CultureInfo.InvariantCulture));
                        Add(clause.TryLength.ToString(CultureInfo.InvariantCulture));
                        Add(clause.HandlerOffset.ToString(CultureInfo.InvariantCulture));
                        Add(clause.HandlerLength.ToString(CultureInfo.InvariantCulture));
                        Add(clause.Flags == ExceptionHandlingClauseOptions.Filter
                            ? clause.FilterOffset.ToString(CultureInfo.InvariantCulture)
                            : "no-filter");
                        Add(GetTypeName(clause.Flags == ExceptionHandlingClauseOptions.Clause
                            ? clause.CatchType
                            : null));
                    }
                    AddBytes(body.GetILAsByteArray());
                }
            }

            sha256.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha256.Hash).ToLowerInvariant();
        }

        private static string GetMethodSignature(MethodBase method)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append(method.Name);
            builder.Append('|');
            if (method is MethodInfo methodInfo)
                builder.Append(GetTypeName(methodInfo.ReturnType));
            builder.Append('|');
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                builder.Append(GetTypeName(parameter.ParameterType));
                builder.Append(';');
            }
            return builder.ToString();
        }

        private static string GetTypeName(Type type)
        {
            if (type == null)
                return string.Empty;
            if (type.IsByRef)
                return GetTypeName(type.GetElementType()) + "&";
            if (type.IsPointer)
                return GetTypeName(type.GetElementType()) + "*";
            if (type.IsArray)
                return GetTypeName(type.GetElementType()) + "[" + type.GetArrayRank() + "]";
            if (type.IsGenericType)
            {
                return (type.GetGenericTypeDefinition().FullName ?? type.Name)
                    + "<" + string.Join(",", type.GetGenericArguments().Select(GetTypeName)) + ">";
            }
            return type.FullName ?? type.Name;
        }
    }
}
