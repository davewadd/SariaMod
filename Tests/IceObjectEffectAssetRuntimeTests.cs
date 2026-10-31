using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;

internal static class IceObjectEffectAssetRuntimeTests
{
    private sealed class Services : IServiceProvider { public object GetService(Type serviceType) => null; }
    private sealed class FixtureContent : ContentManager
    {
        public FixtureContent() : base(new Services(), Path.GetFullPath("Effects")) { }
        // All assets in this fixture are inert GPU substitutes. Load streams are
        // still disposed by the real reader; there is no device to dispose here.
        protected override void Dispose(bool disposing) { }
    }
    private static Effect result;
    private static byte[] payload;
    private static Effect Read(ContentTypeReader<Effect> self, ContentReader input, Effect existing)
    {
        payload = input.ReadBytes(input.ReadInt32());
        return result;
    }
    public static void Run()
    {
        Type reader = typeof(Effect).Assembly.GetType("Microsoft.Xna.Framework.Content.EffectReader");
        MethodInfo method = reader.GetMethod("Read", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        Func<ContentTypeReader<Effect>, ContentReader, Effect, Effect> read = Read;
        result = (Effect)FormatterServices.GetUninitializedObject(typeof(Effect)); GC.SuppressFinalize(result);
        payload = null;
        HookEndpointManager.Add(method, read);
        try
        {
            using var content = new FixtureContent();
            Effect loaded = content.Load<Effect>("IceObjectFrost");
            if (!ReferenceEquals(loaded, result) || payload == null
                || !payload.SequenceEqual(File.ReadAllBytes("Effects/IceObjectFrost.fxb")))
                throw new Exception("FAIL: real XNB loader did not deliver the compiled frost effect payload intact.");
            Console.WriteLine($"Completed 1 frost effect asset-loader check (real FNA XNB loader, {payload.Length} shader bytes, GPU creation mocked).");
        }
        finally { HookEndpointManager.Remove(method, read); result = null; payload = null; }
    }
}
