using Terraria;
using Terraria.GameInput;

namespace RenderReprise.Common;

partial class TargetChunkManager
{
    private sealed class DrawState
    {
        private readonly int magmaFrame = Main.magmaBGFrame;
        private readonly int magmaCounter = Main.magmaBGFrameCounter;
        private readonly float scale = Main.essScale;
        private readonly int direction = Main.essDir;
        private readonly bool backGore = Main.drawBackGore;
        private readonly int underground = Main.undergroundBackground;
        private readonly int oldUnderground = Main.oldUndergroundBackground;
        private readonly float transition = Main.ugBackTransition;
        private readonly float[] alphas = [.. Main.liquidAlpha];

        public void Restore()
        {
            Main.magmaBGFrame = magmaFrame;
            Main.magmaBGFrameCounter = magmaCounter;
            Main.essScale = scale;
            Main.essDir = direction;
            Main.drawBackGore = backGore;
            Main.undergroundBackground = underground;
            Main.oldUndergroundBackground = oldUnderground;
            Main.ugBackTransition = transition;
            alphas.CopyTo(Main.liquidAlpha, 0);
        }
    }

    private static void SetZoom_World_KeepMousePosition(On_PlayerInput.orig_SetZoom_World orig)
    {
        orig();

        if (pass is null || capture is not null)
        {
            return;
        }

        var scale = pass.MouseScale;
        var offset = pass.MouseOffset;
        Main.mouseX = (int)(Main.mouseX * scale.X + offset.X);
        Main.mouseY = (int)(Main.mouseY * scale.Y + offset.Y);
        Main.lastMouseX = (int)(Main.lastMouseX * scale.X + offset.X);
        Main.lastMouseY = (int)(Main.lastMouseY * scale.Y + offset.Y);
    }

    private static void FindWaterfalls_UseWholeView(On_WaterfallManager.orig_FindWaterfalls orig, WaterfallManager self, bool forced)
    {
        if (capture is null && !NeedsChunks())
        {
            orig(self, forced);
            return;
        }

        var position = Main.screenPosition;
        var size = Main.ScreenSize;
        try
        {
            var extent = capture?.Size ?? Main.Camera.ScaledSize.ToPoint();
            Main.screenPosition = capture?.Origin ?? Main.Camera.ScaledPosition;
            Main.screenWidth = extent.X;
            Main.screenHeight = extent.Y;
            orig(self, forced);
        }
        finally
        {
            Main.screenPosition = position;
            Main.screenWidth = size.X;
            Main.screenHeight = size.Y;
        }
    }

    private static void RenderBackground_AnchorParallax(On_Main.orig_RenderBackground orig, Main self)
    {
        if (capture is { Settings.CaptureBackground: false })
        {
            return;
        }

        if (pass is null)
        {
            orig(self);
            return;
        }

        var x = Main.screenPosition.X;
        var anchor = pass.Anchor.X;
        var parallax = Main.caveParallax;
        var brightness = Lighting.GlobalBrightness;
        try
        {
            if (x != anchor && x != 0f)
            {
                Main.caveParallax = (anchor * parallax + (x - anchor)) / x;
            }

            orig(self);
        }
        finally
        {
            Main.caveParallax = parallax;
            Lighting.GlobalBrightness = brightness;
        }
    }

    private static int PickBackground_UseCameraCenter(On_Main.orig_DrawBackground_PickUndergroundBackgroundStyle orig, double magmaLayer)
    {
        var position = Main.screenPosition;
        try
        {
            Main.screenPosition = pass?.Anchor ?? position;
            return orig(magmaLayer);
        }
        finally
        {
            Main.screenPosition = position;
        }
    }
}
