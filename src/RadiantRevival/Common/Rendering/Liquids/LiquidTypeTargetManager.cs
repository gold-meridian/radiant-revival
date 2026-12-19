using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent.Liquid;
using Terraria.Graphics;
using Terraria.ModLoader;

namespace RadiantRevival.Common.Rendering.Liquids;

/// <summary>
///     The type responsible for the construction of
///     a dedicated render target that encodes
///     liquid type information on-screen.
/// </summary>
public static class LiquidTypeTargetManager
{
    private sealed class Data : IStatic<Data>
    {
        public required RenderTargetLease Target { get; init; }

        public static Data LoadData(Mod mod)
        {
            return Main.RunOnMainThread(
                () => new Data
                {
                    Target = ScreenspaceTargetProvider.Shared.Create(Graphics.Device, (w, h) => (w, h)),
                }
            ).GetAwaiter().GetResult();
        }

        public static void UnloadData(Data data)
        {
            Main.RunOnMainThread(
                data.Target.Dispose
            );
        }
    }

    private static int previousSpriteIndex;

    private static Texture2D? previousSpriteTexture;

    private record Entry(TileBatch.SpriteData VertexData, Texture2D Texture);

    private static readonly Queue<Entry> cache = [with(8192)];

    internal static Vector2 ScreenPositionCache;

    /// <summary>
    ///     The render target associated with this manager.
    /// </summary>
    public static RenderTargetLease TargetLease => Data.Instance.Target;

    [OnLoad]
    internal static void Load()
    {
        IL_LiquidRenderer.DrawNormalLiquids += RegisterCacheNormal;
        IL_LiquidRenderer.DrawShimmer += RegisterCacheShimmer;
        On_Main.RenderToTargets += RenderToTarget;
        On_TileBatch.GetNextSpriteIndex_Texture2D += CachePreviouSpriteIndex;
    }

    private static void RenderToTarget(On_Main.orig_RenderToTargets orig, Main self)
    {
        orig(self);

        if (cache.Count >= 1)
        {
            using var _ = TargetLease.Scope(clearColor: Color.Transparent);

            Main.tileBatch.End();
            Main.tileBatch.Begin();

            while (cache.TryDequeue(out var entry))
            {
                var source = new Rectangle((int)entry.VertexData.Source.X, (int)entry.VertexData.Source.Y, (int)entry.VertexData.Source.Z, (int)entry.VertexData.Source.W);
                var destination = entry.VertexData.Destination;
                Color color;

                // Lava.
                if (entry.Texture == LiquidRenderer.Instance._liquidTextures[1].Value)
                    color = new Color(255, 0, 0, 0);

                // Honey.
                else if (entry.Texture == LiquidRenderer.Instance._liquidTextures[11].Value)
                    color = new Color(0, 255, 0, 0);

                // Shimmer.
                else if (entry.Texture == LiquidRenderer.Instance._liquidTextures[14].Value)
                    color = new Color(0, 0, 255, 0);

                // Water.
                else
                    color = new Color(0, 0, 0, 255);

                destination.X += Main.waterTarget.Position.X - Main.screenPosition.X;
                destination.Y += Main.waterTarget.Position.Y - Main.screenPosition.Y;
                Main.tileBatch.Draw(entry.Texture, destination, source, color, entry.VertexData.Origin, entry.VertexData.Effects, entry.VertexData.Rotation);
            }

            ScreenPositionCache = Main.waterTarget.Position - Main.screenPosition;

            Main.tileBatch.End();
        }
    }

    private static int CachePreviouSpriteIndex(On_TileBatch.orig_GetNextSpriteIndex_Texture2D orig, TileBatch self, Texture2D texture)
    {
        var result = orig(self, texture);
        previousSpriteIndex = result;
        previousSpriteTexture = texture;

        return result;
    }

    private static void RegisterCacheNormal(ILContext il)
    {
        var c = new ILCursor(il);
        var drawMethod = typeof(TileBatch).GetMethod(nameof(TileBatch.Draw),
        [
            typeof(Texture2D), typeof(Vector2), typeof(Rectangle), typeof(VertexColors), typeof(Vector2), typeof(float), typeof(SpriteEffects)
        ])!;
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt(drawMethod));

        c.Emit(OpCodes.Ldarg, 5);
        c.EmitDelegate((bool background) =>
        {
            if (background)
                return;

            var vertexData = Main.tileBatch._spriteDataQueue[previousSpriteIndex];
            cache.Enqueue(new Entry(vertexData, previousSpriteTexture!));
        });
    }

    private static void RegisterCacheShimmer(ILContext il)
    {
        var c = new ILCursor(il);
        var drawMethod = typeof(TileBatch).GetMethod(nameof(TileBatch.Draw),
        [
            typeof(Texture2D), typeof(Vector2), typeof(Rectangle), typeof(VertexColors), typeof(Vector2), typeof(float), typeof(SpriteEffects)
        ])!;
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt(drawMethod));

        c.Emit(OpCodes.Ldarg_3);
        c.EmitDelegate((bool background) =>
        {
            if (background)
                return;

            var vertexData = Main.tileBatch._spriteDataQueue[previousSpriteIndex];
            cache.Enqueue(new Entry(vertexData, previousSpriteTexture!));
        });
    }
}