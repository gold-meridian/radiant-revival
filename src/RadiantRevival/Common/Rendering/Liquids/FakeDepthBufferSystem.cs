using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using System;
using System.Diagnostics;
using System.Reflection;
using RenderReprise.Common;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ModLoader;

namespace RadiantRevival.Common.Rendering.Liquids;

/// <summary>
///     The system responsible for the construction
///     of a fake depth buffer that works universally
///     across all game contexts.
/// </summary>
[Autoload(Side = ModSide.Client)]
public static class FakeDepthBufferSystem
{
    private readonly struct InterceptionScope : IDisposable
    {
        private readonly float previousDepthValue;

        public InterceptionScope(float depthValue)
        {
            previousDepthValue = FakeDepthBufferSystem.depthValue;
            FakeDepthBufferSystem.depthValue = depthValue;
            interceptionScopeDepth++;
        }

        public readonly void Dispose()
        {
            depthValue = previousDepthValue;
            interceptionScopeDepth--;
            Debug.Assert(interceptionScopeDepth >= 0);
        }
    }

    private static RenderTarget2D? scene;

    private static int startupDelay;

    private static int interceptionScopeDepth;

    private static float depthValue;

    private static InterceptionScope activeScope;

    /// <summary>
    ///     Whether a depth buffer interceptions is active currently or not.
    /// </summary>
    public static bool InterceptionActive => interceptionScopeDepth >= 1;

#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.
    /// <summary>
    ///     The game's depth buffer.
    /// </summary>
    public static RenderTargetLease DepthBuffer { get; private set; }
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.

    [OnLoad]
    internal static void Load()
    {
        Main.RunOnMainThread(() => DepthBuffer = ScreenspaceTargetProvider.Shared.Create(Main.instance.GraphicsDevice, RenderTargetDescriptor.DefaultPreserveContents)).GetAwaiter().GetResult();

        IL_Main.DoDraw += PlaceScopes_General;
        IL_Main.DoDraw_WallsTilesNPCs += PlaceScopes_WallsTilesNpcs;
        On_Main.RenderTiles += PreserveRtStateProperty_Tiles;
        On_Main.RenderTiles2 += PreserveRtStateProperty_Tiles2;
        On_Main.RenderWater += PreserveRtStateProperty_Water;
        On_Main.RenderWalls += PreserveRtStateProperty_Walls;
        On_Main.RenderBackground += PreserveRtStateProperty_RenderBackground;
        On_Main.DrawPlayers_AfterProjectiles += WorkWithPlayers;
        MonoModHooks.Add(typeof(SpriteBatch).GetMethod(nameof(SpriteBatch.DrawPrimitives), BindingFlags.NonPublic | BindingFlags.Instance), InterceptSpritebatchShader);
        ChunkedWorldRenderer.OnChunkRendered += CompositeDepth;
    }

    [OnUnload]
    internal static void Unload()
    {
        Main.RunOnMainThread(DepthBuffer.Dispose);
    }

    private static void CompositeDepth()
    {
        ChunkedWorldRenderer.CompositeChunk(DepthBuffer.Target);
    }

    // TODO: This is to ensure each chunk draws only into its own scene, but the
    //       necessity of the safeguards here are dubious.
    private static void ResetDepth()
    {
        interceptionScopeDepth = 0;
        depthValue = 0f;
        scene = Graphics.Device.renderTargetCount == 1 ? Graphics.Device.renderTargetBindings[0].RenderTarget as RenderTarget2D : null;

        using (DepthBuffer.Scope(clearColor: Color.Transparent)) { }
    }

    [ModSystemHooks.OnWorldLoad]
    internal static void OnWorldLoad() => startupDelay = 0;

    [ModSystemHooks.PostUpdateNPCs]
    internal static void PostUpdateNPCs() => startupDelay++;

    private static void PlaceScopes_General(ILContext il)
    {
        var c = new ILCursor(il);

        // Background rendering.
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt<ScreenDarkness>(nameof(ScreenDarkness.DrawBack)));
        c.GotoPrev(MoveType.Before, i => i.MatchLdsfld<Main>(nameof(Main.shimmerAlpha)));
        c.EmitDelegate(ResetDepth);
        Enter(c, 0.05f);
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt<ScreenDarkness>(nameof(ScreenDarkness.DrawBack)));
        Exit(c);

        // After-tiles and projectiles.
        var postDrawTiles = typeof(SystemLoader).GetMethod(nameof(SystemLoader.PostDrawTiles))!;
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt(postDrawTiles));
        Enter(c, 0.3f);
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawProjectiles)));
        Exit(c);

        // Players.
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawPlayers_AfterProjectiles)));
        Enter(c, 0.35f);
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawCachedNPCs)));
        Exit(c);

        // Items.
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawItems)));
        Enter(c, 0.4f);
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawItems)));
        Exit(c);

        // Rain.
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawRain)));
        Enter(c, 0.45f);
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawRain)));
        Exit(c);

        // Gore.
        Enter(c, 0.5f);
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt<SpriteBatch>(nameof(SpriteBatch.End)));
        Exit(c);
    }

    private static void PlaceScopes_WallsTilesNpcs(ILContext il)
    {
        var c = new ILCursor(il);

        // Walls and DrawBlack (beloathed).
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt<Main>(nameof(Main.CacheProjDraws)));
        Enter(c, 0.1f);
        c.GotoNext(MoveType.Before, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawWoF)));
        Exit(c);

        // WoF and other behild-solid-tiles stuff.
        Enter(c, 0.15f);
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DrawCachedNPCs)));
        Exit(c);

        // Non-solid tiles.
        Enter(c, 0.2f);
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DoDraw_Tiles_NonSolid)));
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt<SpriteBatch>(nameof(SpriteBatch.End)));
        Exit(c);

        // NPCs and solid tiles.
        Enter(c, 0.25f);
        c.GotoNext(MoveType.After, i => i.MatchCallOrCallvirt<Main>(nameof(Main.DoDraw_DrawNPCsOverTiles)));
        Exit(c);
    }

    private static void PreserveBindings(RenderTargetBinding[] bindings)
    {
        foreach (var binding in bindings)
        {
            if (binding.RenderTarget is not RenderTarget2D rt)
            {
                continue;
            }

            rt.RenderTargetUsage = RenderTargetUsage.PreserveContents;
        }
    }

    private static RenderTargetBinding[] GetAndPreserveCurrentBindings()
    {
        var bindings = Main.instance.GraphicsDevice.GetRenderTargets();
        {
            PreserveBindings(bindings);
        }

        return bindings;
    }

    private static void PreserveRtStateProperty_Tiles(On_Main.orig_RenderTiles orig, Main self)
    {
        var originalBindings = GetAndPreserveCurrentBindings();
        orig(self);
        self.GraphicsDevice.SetRenderTargets(originalBindings);
    }

    private static void PreserveRtStateProperty_Tiles2(On_Main.orig_RenderTiles2 orig, Main self)
    {
        var originalBindings = GetAndPreserveCurrentBindings();
        orig(self);
        self.GraphicsDevice.SetRenderTargets(originalBindings);
    }

    private static void PreserveRtStateProperty_Water(On_Main.orig_RenderWater orig, Main self)
    {
        var originalBindings = GetAndPreserveCurrentBindings();
        orig(self);
        self.GraphicsDevice.SetRenderTargets(originalBindings);
    }

    private static void PreserveRtStateProperty_Walls(On_Main.orig_RenderWalls orig, Main self)
    {
        var originalBindings = GetAndPreserveCurrentBindings();
        orig(self);
        self.GraphicsDevice.SetRenderTargets(originalBindings);
    }

    private static void PreserveRtStateProperty_RenderBackground(On_Main.orig_RenderBackground orig, Main self)
    {
        var originalBindings = GetAndPreserveCurrentBindings();
        orig(self);
        self.GraphicsDevice.SetRenderTargets(originalBindings);
    }

    private static void WorkWithPlayers(On_Main.orig_DrawPlayers_AfterProjectiles orig, Main self)
    {
        using var target = RenderTargetPool.Shared.Rent(Graphics.Device, Main.screenWidth, Main.screenHeight);
        using (Main.spriteBatch.Scope())
        using (target.Scope(clearColor: Color.Transparent))
            orig(self);

        using (Main.spriteBatch.Scope())
        {
            var viewportArea = new Rectangle(0, 0, Graphics.Device.Viewport.Width, Graphics.Device.Viewport.Height);
            Main.spriteBatch.Begin();
            Main.spriteBatch.Draw(target.Target, viewportArea, Color.White);
            Main.spriteBatch.End();
        }
    }

    private static void Enter(ILCursor c, float depth)
    {
        c.EmitDelegate(
            () =>
            {
                activeScope = new InterceptionScope(depth);
            }
        );
    }

    private static void Exit(ILCursor c)
    {
        c.EmitDelegate(activeScope.Dispose);
    }

    private static void InterceptSpritebatchShader(Action<SpriteBatch, Texture, int, int> orig, SpriteBatch self, Texture texture, int baseSprite, int batchSize)
    {
        if (startupDelay <= 3 || Main.gameMenu || DepthBuffer is null || !InterceptionActive
         || scene is null || self.GraphicsDevice.renderTargetCount != 1
         || self.GraphicsDevice.renderTargetBindings[0].RenderTarget != scene)
        {
            orig(self, texture, baseSprite, batchSize);
            return;
        }

        var interceptionHappened = false;
        var gd = self.GraphicsDevice;
        var originalBindings = GetAndPreserveCurrentBindings();
        try
        {
            if (self.customEffect is null && self.sortMode != SpriteSortMode.Immediate)
            {
                interceptionHappened = true;

                var viewport = self.GraphicsDevice.Viewport;
                var projection = Matrix.CreateOrthographicOffCenter(0f, viewport.Width, viewport.Height, 0f, -1f, 1f);
                var shader = Assets.WaterReflections.DepthBufferShader.Asset.Value;
                shader.Parameters["value"].SetValue(depthValue);
                shader.Parameters["viewProjectionMatrix"].SetValue(self.transformMatrix * projection);
                self.customEffect = shader;

                gd.SetRenderTargets([.. originalBindings, DepthBuffer.Target]);
            }

            orig(self, texture, baseSprite, batchSize);
        }
        finally
        {
            if (interceptionHappened)
            {
                gd.SetRenderTargets(originalBindings);
                self.customEffect = null;
            }
        }
    }
}
