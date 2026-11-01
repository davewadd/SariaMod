using System;
using SariaMod.Items.Strange;

internal static class PsychicFieldRulesTests
{
    private static int checks;
    private static bool LiveField(ulong id, byte team) => true;
    private static void Check(bool condition, string label)
    { checks++; if (!condition) throw new InvalidOperationException(label); }

    private static void Main()
    {
        TeamRules();
        Marks();
        Accounts();
        Limits();
        Storage();
        Console.WriteLine($"Psychic field model: {checks} checks passed.");
    }

    private static void TeamRules()
    {
        for (int a = -1; a <= 6; a++)
            for (int b = -1; b <= 6; b++)
            {
                bool valid = a >= 0 && a < 6 && b >= 0 && b < 6;
                Check(PsychicFieldRules.CanLinkTeams(a, b) == (valid && a == b), "link teams");
                Check(PsychicFieldRules.CanUseTeam(a, b) == (valid && (a == 0 || b == 0 || a == b)), "eligible teams");
            }
    }

    private static void Marks()
    {
        var marks = new PsychicFieldMarks();
        for (ulong id = 1; id <= 7; id++) Check(marks.Touch(id, 2, 100), "distinct field");
        Check(marks.Count == 7 && marks.Power(2) == 6, "seven retained, six displayed");
        Check(marks.Touch(1, 2, 200) && marks.Count == 7, "same field refresh");
        Check(marks.Prune(340, LiveField) && marks.Count == 1 && marks.Power(2) == 1, "independent expiry");
        Check(marks[0].FieldId == 1, "refreshed field retained");
        marks.Touch(8, 1, 350);
        marks.Touch(9, 0, 350);
        Check(marks.HasUsableMark(3), "neutral barrier available to colored player");
        marks.Touch(10, 4, 360);
        Check(marks.Power(2) == 0 && marks.Count == 3, "fourth team removes oldest team");
        marks.Touch(11, 5, 360);
        Check(marks.Power(0) == 0 && marks.Power(1) == 1, "equal touch evicts smaller team ID");
        Check(marks.HasUsableMark(0) && !marks.HasUsableMark(3), "neutral attacker and incompatible attacker");
        marks.Touch(8, 4, 370);
        Check(marks.Count == 3 && marks.Power(1) == 0 && marks.Power(4) == 2, "same field team change");
        marks.RemoveField(8);
        Check(marks.Count == 2 && marks.Power(4) == 1, "remove one originating field");
        marks.Prune(380, (id, team) => id != 10);
        Check(marks.Count == 1, "dead field removed before linger ends");
        marks.Clear();
        marks.Touch(1, 2, uint.MaxValue - 20);
        Check(!marks.Prune(218, LiveField), "mark alive across clock wrap");
        Check(marks.Prune(219, LiveField) && marks.Count == 0, "mark expires across clock wrap");
        marks.Touch(1, 2, 240);
        Check(marks.Prune(241, null) && marks.Count == 0, "unverified origin fails closed");
        for (ulong id = 1; id <= 1000; id++) Check(marks.Touch(id, 1, 100), "bounded contributor admission");
        Check(!marks.Touch(1001, 1, 100) && marks.Count == 1000, "contributor bound");
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (uint frame = 101; frame < 201; frame++)
            for (ulong id = 1; id <= 1000; id++) marks.Touch(id, 1, frame);
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "100000 warm mark refreshes allocate nothing");
        marks.RemoveField(501);
        Check(marks.Touch(1000, 1, 201) && marks.Count == 999, "shifted contribution index refreshes existing field");
        Check(marks.Touch(501, 1, 201) && marks.Count == 1000, "removed contribution can be reinserted exactly once");
        marks.Clear();
        Check(marks.Count == 0 && marks.Power(1) == 0 && !marks.HasUsableMark(0), "mark clear");
    }

    private static PsychicPelletAccount Reserve(PsychicPelletAccounts accounts, int owner,
        PsychicPelletKind kind, ulong field = 0, int owned = 3, uint session = 1, uint tick = 100)
    {
        Check(accounts.TryReserve(owner, session, kind, field, 100, kind != PsychicPelletKind.Ordinary,
            owned, tick, out var entry), "reserve");
        return entry;
    }

    private static void Accounts()
    {
        var accounts = new PsychicPelletAccounts(255);
        Check(!accounts.TryReserve(0, 1, PsychicPelletKind.Ordinary, 0, 100, false, 0, 0, out _), "no world");
        accounts.Reset(42);
        var one = Reserve(accounts, 0, PsychicPelletKind.FieldExtra, 101);
        Check(accounts.HasFieldExtra(0, 1, 101) && accounts.ExtraCount(0) == 1, "pending occupies barrier");
        Check(!accounts.TryReserve(0, 1, PsychicPelletKind.FieldExtra, 101, 100, false, 3, 100, out _), "duplicate barrier rejected");
        Check(!accounts.HasFieldExtra(1, 1, 101) && !accounts.HasFieldExtra(0, 2, 101), "owner/session isolation");
        var other = Reserve(accounts, 1, PsychicPelletKind.FieldExtra, 101);
        Check(!accounts.TryCommit(43, one.Ticket, 0, 1, 4, 7), "wrong world");
        Check(!accounts.TryCommit(42, one.Ticket, 0, 2, 4, 7), "wrong owner session");
        Check(!accounts.TryCommit(42, one.Ticket, 0, 1, 1000, 7), "native sentinel rejected");
        Check(accounts.TryCommit(42, one.Ticket, 0, 1, 4, 7), "commit");
        Check(accounts.TryCommit(42, one.Ticket, 0, 1, 4, 7) && accounts.Count == 2, "idempotent commit");
        Check(!accounts.TryCommit(42, other.Ticket, 1, 1, 4, 7), "physical slot cannot alias across owners");
        Check(accounts.TryCommit(42, other.Ticket, 1, 1, 5, 7), "identity namespaces separate");
        var ordinary = Reserve(accounts, 0, PsychicPelletKind.Ordinary);
        Check(!accounts.TryCommit(42, ordinary.Ticket, 0, 1, 6, 7), "same owner identity cannot alias");
        Check(!accounts.TryCommit(42, ordinary.Ticket, 0, 1, 4, 8), "same owner slot cannot alias");
        Check(accounts.TryCommit(42, ordinary.Ticket, 0, 1, 6, 8), "separate ordinary slot");
        Check(accounts.ExtraCount(0) == 1, "ordinary test pellets excluded from extras");
        Check(!accounts.TryRelease(42, one.Ticket, 1, 1, out _), "wrong owner release");
        Check(accounts.TryRelease(42, one.Ticket, 0, 1, out var retired) && retired.FieldId == 101, "retire exact metadata");
        Check(!accounts.TryRelease(42, one.Ticket, 0, 1, out _), "no duplicate retirement/credit");
        Check(!accounts.HasFieldExtra(0, 1, 101) && accounts.Count == 2, "retirement frees only own allowance");
        Reserve(accounts, 0, PsychicPelletKind.FieldExtra, 101);
        accounts.RemoveOwner(0);
        Check(accounts.Count == 1 && accounts.ExtraCount(0) == 0 && accounts.ExtraCount(1) == 1, "disconnect cleanup");
        var pending = Reserve(accounts, 0, PsychicPelletKind.FieldExtra, 103, tick: uint.MaxValue - 20);
        accounts.ExpireReservations(278);
        Check(accounts.TryGet(42, pending.Ticket, out _), "pending alive across wrap");
        accounts.ExpireReservations(279);
        Check(!accounts.TryGet(42, pending.Ticket, out _) && accounts.Count == 1, "pending expires, active retained");
        accounts.Reset(44);
        Check(accounts.Count == 0 && accounts.ExtraCount(1) == 0, "world clear");
        Reserve(accounts, 0, PsychicPelletKind.FieldExtra, 101);
        Check(!accounts.TryCommit(42, 1, 0, 1, 1, 1), "old world ticket cannot attach to new world");
    }

    private static void Limits()
    {
        for (int owned = 0; owned <= 3; owned++)
        {
            var accounts = new PsychicPelletAccounts(255);
            accounts.Reset(1);
            int cap = 10 + 2 * owned;
            Check(PsychicFieldRules.ExtraCapacity(owned) == cap, "personal cap is 10 plus 2 per owned barrier");
            for (int n = 0; n < cap; n++) Reserve(accounts, 0, PsychicPelletKind.FieldExtra, (ulong)n + 1, owned);
            Check(!accounts.TryReserve(0, 1, PsychicPelletKind.PsychicBonus, 0, 100, true, owned, 100, out _), "shared personal cap");
            Check(accounts.ExtraCount(0) == cap, "expected cap");
            Check(!accounts.TryReserve(0, 1, PsychicPelletKind.FieldExtra, 100, 100, false, 0, 100, out _), "lost fields block new additions");
            Check(accounts.ExtraCount(0) == cap, "existing overflow retained");
            Reserve(accounts, 0, PsychicPelletKind.Ordinary, owned: owned);
        }
        var world = new PsychicPelletAccounts(255);
        world.Reset(1);
        int worldCap = PsychicFieldRules.WorldPelletCapacity;
        Check(worldCap == 700, "world limit is 700");
        // Natural pellets fill the world: 16 barrier pellets per player.
        for (int i = 0; i < worldCap; i++)
            Reserve(world, i / PsychicFieldRules.HardExtraCapacity, PsychicPelletKind.FieldExtra,
                (ulong)(i % PsychicFieldRules.HardExtraCapacity) + 1);
        Check(world.NaturalCount == worldCap && !world.TryReserve(200, 1, PsychicPelletKind.PsychicBonus,
            0, 100, true, 3, 100, out _), "world cap includes governed pellets and pending grants");
        world.RemoveOwner(0);
        Check(world.NaturalCount == worldCap - PsychicFieldRules.HardExtraCapacity, "owner cleanup frees world room");
        var examples = new PsychicPelletAccounts(255);
        examples.Reset(1);
        for (ulong i = 1; i <= 3; i++) Reserve(examples, 0, PsychicPelletKind.FieldExtra, i, 1);
        Reserve(examples, 0, PsychicPelletKind.PsychicBonus, owned: 1);
        Check(examples.ExtraCount(0) == 4, "own1 cluster3 yields4");
        for (ulong i = 4; i <= 11; i++) Reserve(examples, 0, PsychicPelletKind.FieldExtra, i, 1);
        Check(!examples.TryReserve(0, 1, PsychicPelletKind.FieldExtra, 12, 100, false, 1, 100, out _)
            && examples.ExtraCount(0) == 12, "one owned barrier stops at twelve");
        examples.RemoveOwner(0);
        for (ulong i = 1; i <= 5; i++) Reserve(examples, 0, PsychicPelletKind.FieldExtra, i, 2);
        for (int i = 0; i < 2; i++) Reserve(examples, 0, PsychicPelletKind.PsychicBonus, owned: 2);
        for (ulong i = 8; i <= 14; i++) Reserve(examples, 0, PsychicPelletKind.FieldExtra, i, 2);
        Check(!examples.TryReserve(0, 1, PsychicPelletKind.FieldExtra, 15, 100, false, 2, 100, out _)
            && examples.ExtraCount(0) == 14, "two owned barriers stop at fourteen");
        examples.RemoveOwner(0);
        for (ulong i = 1; i <= 16; i++) Reserve(examples, 0, PsychicPelletKind.FieldExtra, i, 3);
        Check(!examples.TryReserve(0, 1, PsychicPelletKind.PsychicBonus, 0, 100, true, 3, 100, out _)
            && examples.ExtraCount(0) == PsychicFieldRules.HardExtraCapacity && PsychicFieldRules.HardExtraCapacity == 16,
            "three owned barriers reach the hard cap of sixteen");
    }

    private static void Storage()
    {
        Check(PsychicFieldRules.AddStoredPower(49, 10, 0) == 50, "base storage");
        Check(PsychicFieldRules.AddStoredPower(49, 100, 3) == 80, "own fields storage");
        Check(PsychicFieldRules.AddStoredPower(73, 1, 0) == 73, "overflow preserved, addition refused");
        Check(PsychicFieldRules.AddStoredPower(73, 1, 3) == 74, "room after restoring fields");
        Check(PsychicFieldRules.AddStoredPower(80, int.MaxValue, 3) == 80, "no storage integer overflow");
        Check(PsychicFieldRules.AddStoredPower(100, 0, 3) == 100, "older overflow is not truncated");
        Check(PsychicFieldRules.AddStoredPower(int.MaxValue, 1, 3) == int.MaxValue, "overflow addition refused safely");
        Check(PsychicFieldRules.AddStoredPower(50, -1, 0) == 50, "negative addition not spending");
        for (int current = 0; current <= 50; current++)
            for (int produced = 0; produced <= 20; produced++)
                for (int spawned = 0; spawned <= Math.Min(10, current + produced); spawned++)
                    Check(PsychicFieldRules.StoredPowerAfterBatch(current, produced, spawned, 0)
                        == Math.Min(50, current + produced - spawned), "existing automatic spending preserved within original storage range");
        Check(PsychicFieldRules.StoredPowerAfterBatch(73, 3, 10, 0) == 66, "overflow spends normally without truncation after field loss");
        Check(PsychicFieldRules.StoredPowerAfterBatch(73, 3, 0, 0) == 73, "failed whole batch preserves existing overflow and refuses new surplus");
        Check(PsychicFieldRules.StoredPowerAfterBatch(73, 3, 5, 0) == 71, "partial batch only spends reserve actually consumed");
        Check(PsychicFieldRules.StoredPowerAfterBatch(73, 3, 0, 3) == 76, "failed batch may store produced surplus within own-field capacity");
        Check(PsychicFieldRules.StoredPowerAfterBatch(79, 3, 0, 3) == 80, "batch additions respect expanded capacity");
        Check(PsychicFieldRules.StoredPowerAfterBatch(int.MaxValue, int.MaxValue, 0, 0) == int.MaxValue, "batch storage arithmetic cannot overflow");
    }
}
