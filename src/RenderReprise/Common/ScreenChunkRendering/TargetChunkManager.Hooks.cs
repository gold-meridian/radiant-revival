using System.Diagnostics;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.Cil;
using Terraria;
using Terraria.ModLoader;

namespace RenderReprise.Common;

partial class TargetChunkManager
{
    private static void DoDraw_ChunkWorld(ILContext il)
    {
        var c = new ILCursor(il);

        var jumpWorldTarget = c.DefineLabel();

        var skipTargets = default(ILLabel?);
        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.RenderToTargets)));
        c.GotoPrev(MoveType.After, x => x.MatchBrtrue(out skipTargets));
        {
            Debug.Assert(skipTargets is not null);
        }

        c.EmitDelegate(DeferTargets);
        c.EmitBrtrue(skipTargets);

        c.GotoNext(MoveType.After, x => x.MatchCall(typeof(SystemLoader), nameof(SystemLoader.ModifyTransformMatrix)));
        c.EmitDelegate(RenderDeferredTargets);

        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawBG)));
        c.GotoNext(MoveType.After, x => x.MatchStsfld<Main>(nameof(Main.screenPosition)));
        c.EmitDelegate(BeginWorld);
        c.MarkLabel(jumpWorldTarget);

        c.GotoNext(x => x.MatchCall<Main>(nameof(Main.DrawPaladinsShield)));
        c.GotoNext(MoveType.After, x => x.MatchCallvirt<SpriteBatch>(nameof(SpriteBatch.End)));
        c.EmitDelegate(NextChunk);
        c.EmitBrtrue(jumpWorldTarget);
    }
}
