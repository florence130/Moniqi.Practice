using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public enum SanctityRouteProfile { LegacyPractice, PinnedAsuRoutes }

public sealed record SanctityKnightRoute(uint Oid,string ActorKey,Vec2[] Points);

public sealed partial class DsrEncounter
{
    public SanctityRouteProfile SanctityProfile { get; }
    public bool? PinnedSanctityClockwise { get; private set; }
    public IReadOnlyList<SanctityKnightRoute> PinnedSanctityRoutes { get; private set; }=Array.Empty<SanctityKnightRoute>();

    private void ClearSanctityRoutes()
    {
        PinnedSanctityClockwise=null;PinnedSanctityRoutes=Array.Empty<SanctityKnightRoute>();
    }

    private void PreparePinnedSanctityChoice()
    {
        if(Phase!=Phase.P2Thordan||SanctityProfile!=SanctityRouteProfile.PinnedAsuRoutes||PinnedSanctityClockwise.HasValue)return;
        var cast=Timeline.FirstOrDefault(e=>e.ActionId==25552&&e.Kind=="CastStart"&&e.Group=="P2SanctityOfTheWard");
        if(cast==null||Time<cast.At-4.23f)return;
        PinnedSanctityClockwise=random.Next(2)==0;
        var sign=PinnedSanctityClockwise.Value?1f:-1f;
        Vec2[] adelphel=[new(5*sign,0),new(0,21),new(-19.4f*sign,-8),new(14.8f*sign,-14.8f)];
        PinnedSanctityRoutes=[new(0x3139,"SerAdelphel",adelphel),new(0x3158,"SerJanlenoux",adelphel.Select(p=>p*-1).ToArray())];
    }

    private void PreparePinnedSanctityHazards(float at)
    {
        foreach(var route in PinnedSanctityRoutes)
        {
            var p=route.Points;
            for(var i=0;i<3;i++)
            {
                var delta=p[i+1]-p[i];
                H(Shape.Rect,25570,"圣杖光刃冲锋",p[i],at+i*2.1f,facing:Vec2.Angle(delta),length:delta.Length,width:3).ActorKey=route.ActorKey;
            }
            Vec2[] orbs=[p[0],(p[0]+p[1])/2,p[1],p[1]+(p[2]-p[1])/3,p[1]+(p[2]-p[1])*(2f/3),p[2],p[2]+(p[3]-p[2])/3,p[2]+(p[3]-p[2])*(2f/3),p[3]];
            for(var i=0;i<orbs.Length;i++)H(Shape.Circle,25295,"圣杖光球",orbs[i],at+.8f+i*.8f,9);
        }
    }
}
