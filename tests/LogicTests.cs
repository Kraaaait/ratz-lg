using System;
using RatzLg;

// Run with: dotnet run --project tests
static class LogicTests
{
    static int fails;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }

    static int Main()
    {
        var h = new HealthModel { MaxHealth = 100 };
        Check("unknown player starts at max", h.Get(5) == 100);

        int hits = 0; bool killed = false;
        while (!killed && hits < 100) { killed = h.ApplyHit(2, 6, 1, false); hits++; }
        Check($"100 HP at 6 dmg dies on hit 17 (got {hits}, = {hits * 50 - 50} ms of beam at 50 ms)", hits == 17 && h.Get(2) == 0);
        Check("hitting a dead target does nothing", !h.ApplyHit(2, 6, 1, false) && h.Get(2) == 0);

        h.Reset(2);
        Check("reset restores max", h.Get(2) == 100);

        h = new HealthModel { MaxHealth = 100 };
        for (int i = 0; i < 5; i++) h.ApplyHit(1, 6, 2, false);   // attacker 1 at 70
        h.ApplyHit(2, 6, 1, true);
        Check($"vamp heals attacker by damage dealt (70 -> {h.Get(1)})", h.Get(1) == 76);
        for (int i = 0; i < 10; i++) h.ApplyHit(2, 6, 1, true);
        Check($"vamp heal capped at max ({h.Get(1)})", h.Get(1) == 100);

        h = new HealthModel { MaxHealth = 100 };
        for (int i = 0; i < 6; i++) h.ApplyHit(1, 6, 2, false);   // attacker at 64
        for (int i = 0; i < 16; i++) h.ApplyHit(3, 6, 1, false);  // target at 4
        h.ApplyHit(3, 6, 1, true);
        Check($"vamp only heals damage actually dealt (4 of 6: 64 -> {h.Get(1)})", h.Get(1) == 68);

        h = new HealthModel { MaxHealth = 100 };
        h.ApplyHit(1, 100, 2, false);
        h.ApplyHit(3, 6, 1, true);
        Check("dead attacker is not healed by vamp", h.Get(1) == 0);

        h = new HealthModel { MaxHealth = 100 };
        h.ApplyHit(4, 6, 4, true);
        Check("no self-heal from vamp", h.Get(4) == 94);

        var bot = HealthModel.BotKeyOffset + 3;
        h.ApplyHit(bot, 30, 1, false);
        Check("bots have their own health", h.Get(bot) == 70 && h.Get(3) == 100);

        var acc = new Accuracy();
        Check("accuracy is 0 before any shot", acc.Percent == 0);
        for (int i = 0; i < 20; i++) { acc.Shot(); if (i % 4 != 3) acc.Hit(); }   // 15 of 20 cells hit
        Check($"cells hit / cells fired (15/20 = {acc.Percent}%)", acc.Percent == 75);
        acc.Reset(); for (int i = 0; i < 3; i++) acc.Shot(); acc.Hit();
        Check($"rounds to nearest (1/3 = {acc.Percent}%)", acc.Percent == 33);
        acc.Reset(); acc.Shot(); acc.Hit(); acc.Hit();
        Check("hits can never exceed shots", acc.Percent == 100 && acc.Hits == 1);
        acc.Reset(); for (int i = 0; i < 200; i++) acc.Shot(); acc.Hit();
        Check($"1/200 rounds half up ({acc.Percent}%)", acc.Percent == 1);

        Console.WriteLine(fails == 0 ? "all passed" : fails + " failed");
        return fails;
    }
}
