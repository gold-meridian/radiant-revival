using Terraria;
using Terraria.GameInput;

namespace RenderReprise.Common;

partial class ChunkedWorldRenderer
{
    private static void SetZoom_World_KeepMousePosition(On_PlayerInput.orig_SetZoom_World orig)
    {
        orig();

        if (pass is null || capture is not null)
        {
            return;
        }

        var scale = pass.MouseScale;
        var offset = pass.MouseOffset;
        {
            Main.mouseX = (int)(Main.mouseX * scale.X + offset.X);
            Main.mouseY = (int)(Main.mouseY * scale.Y + offset.Y);
            Main.lastMouseX = (int)(Main.lastMouseX * scale.X + offset.X);
            Main.lastMouseY = (int)(Main.lastMouseY * scale.Y + offset.Y);
        }
    }

    private static void FindWaterfalls_UseWholeView(On_WaterfallManager.orig_FindWaterfalls orig, WaterfallManager self, bool forced)
    {
        if (capture is null && !MayNeedChunks)
        {
            orig(self, forced);
            return;
        }

        var oldScreenPosition = Main.screenPosition;
        var oldScreenSize = Main.ScreenSize;
        try
        {
            var size = capture?.Size ?? Main.Camera.ScaledSize.ToPoint();
            {
                Main.screenPosition = capture?.Origin ?? Main.Camera.ScaledPosition;
                Main.screenWidth = size.X;
                Main.screenHeight = size.Y;
            }

            orig(self, forced);
        }
        finally
        {
            Main.screenPosition = oldScreenPosition;
            Main.screenWidth = oldScreenSize.X;
            Main.screenHeight = oldScreenSize.Y;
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
        var oldCaveParallax = Main.caveParallax;
        var oldGlobalBrightness = Lighting.GlobalBrightness;
        try
        {
            if (x != anchor && x != 0f)
            {
                Main.caveParallax = (anchor * oldCaveParallax + (x - anchor)) / x;
            }

            orig(self);
        }
        finally
        {
            Main.caveParallax = oldCaveParallax;
            Lighting.GlobalBrightness = oldGlobalBrightness;
        }
    }

    private static int PickBackground_UseCameraCenter(On_Main.orig_DrawBackground_PickUndergroundBackgroundStyle orig, double magmaLayer)
    {
        if (pass is null)
        {
            return orig(magmaLayer);
        }

        var oldScreenPosition = Main.screenPosition;
        try
        {
            Main.screenPosition = pass.Anchor;
            return orig(magmaLayer);
        }
        finally
        {
            Main.screenPosition = oldScreenPosition;
        }
    }
}
