using KspFlightPlanner.Core.Dispatch;
using KspFlightPlanner.Data;
using KspFlightPlanner.Jobs;
using KspFlightPlanner.KerbinResources;

namespace KspFlightPlanner.Tests;

/// <summary>The Jobs table, the game's copy of it, and Kerbal Resources' check (docs/DISPATCHER.md).</summary>
public sealed class JobTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"kspfp-test-{Guid.NewGuid():N}.db");
    private readonly PlannerDatabase _db;

    public JobTests()
    {
        _db = new PlannerDatabase(_path);
        _db.Initialize();
        _db.ActiveSave = "Test";
    }

    public void Dispose()
    {
        TestDb.Release(_path);
        File.Delete(_path);
    }

    private static readonly Dictionary<string, string> None = [];
    private static JobNeed Engineer(string job, JobWhen when = JobWhen.Throughout) => new("eng-" + job, job, 1, "Engineer", "", JobPlace.Place, when);
    private static JobBook Book(JobSheet sheet) => JobBook.Parse(sheet.Stamp, sheet.Lines);

    private static string? Ask(JobBook book, string job, bool atStart, params DutyKerbal[] onDuty) =>
        JobRules.WhyNot(book, job, 7, "Min Base", "STOT-01", "Minmus", atStart, onDuty, _ => ["Stabur"]);

    [Fact]
    public void Built_in_jobs_are_there_and_refuelling_needs_nobody()
    {
        var jobs = new JobRepository(_db);
        Assert.Equal(BuiltInJobs.All.Select(j => j.Id), jobs.GetJobs().Select(j => j.Id));
        Assert.DoesNotContain(jobs.GetNeeds(), n => n.JobId == BuiltInJobs.Refuel);
        var book = Book(jobs.GetSheet());
        Assert.Null(Ask(book, BuiltInJobs.Refuel, true));
        Assert.Null(Ask(book, BuiltInJobs.Dock, true)); // Traffic Control checks that one itself
        Assert.Null(Ask(new JobBook(), BuiltInJobs.Refuel, true)); // nothing sent yet
    }

    [Fact]
    public void A_rule_added_to_a_job_holds_it_till_someone_is_on_duty()
    {
        var jobs = new JobRepository(_db);
        var before = jobs.GetSheet().Stamp;
        jobs.SaveNeed(Engineer(BuiltInJobs.Refuel));
        Assert.NotEqual(before, jobs.GetSheet().Stamp);
        var book = Book(jobs.GetSheet());
        Assert.Equal("Refuel needs an engineer on duty at Min Base. Stabur is there, off duty.", Ask(book, BuiltInJobs.Refuel, true));
        Assert.NotNull(Ask(book, BuiltInJobs.Refuel, false, new DutyKerbal { Trait = "Engineer", PostId = 8 })); // on duty somewhere else
        Assert.Null(Ask(book, BuiltInJobs.Refuel, false, new DutyKerbal { Trait = "Engineer", PostId = 7 }));

        jobs.SaveNeed(Engineer(BuiltInJobs.Refuel, JobWhen.Start));
        Assert.Null(Ask(Book(jobs.GetSheet()), BuiltInJobs.Refuel, false)); // only asked at the start
        jobs.SaveNeed(Engineer(BuiltInJobs.Refuel) with { Enabled = false });
        Assert.Null(Ask(Book(jobs.GetSheet()), BuiltInJobs.Refuel, true));
    }

    [Fact]
    public void Own_jobs_and_rules_belong_to_the_save_and_built_in_ones_stay()
    {
        var jobs = new JobRepository(_db);
        jobs.SaveJob(new DispatchJob("crew-bus", "Refuel crew bus", "refuel", new Dictionary<string, string> { ["keep"] = "a;b=c" }));
        jobs.SaveNeed(Engineer("crew-bus"));
        Assert.Contains("JOB\tcrew-bus\tRefuel crew bus\trefuel\tkeep=a,b-c", jobs.GetSheet().Lines);
        _db.ActiveSave = "Other";
        Assert.DoesNotContain(jobs.GetJobs(), j => j.Id == "crew-bus");
        _db.ActiveSave = "Test";
        jobs.DeleteJob("crew-bus");
        Assert.DoesNotContain(jobs.GetNeeds(), n => n.JobId == "crew-bus");
        jobs.DeleteJob(BuiltInJobs.Refuel);
        Assert.Contains(jobs.GetJobs(), j => j.Id == BuiltInJobs.Refuel);
        Assert.Throws<ArgumentException>(() => jobs.SaveJob(BuiltInJobs.All[0]));
    }

    [Fact]
    public void An_automation_keeps_its_steps_in_order_through_a_rebuild()
    {
        var jobs = new JobRepository(_db);
        jobs.SaveJob(new DispatchJob("crew-bus", "Refuel crew bus", "refuel", None));
        jobs.SaveNeed(Engineer("crew-bus"));
        var automations = new AutomationRepository(_db);
        AutomationStep Step(string job, string place) => new(job, "c", "STOT-01", "p", place, new Dictionary<string, string> { ["keepDv"] = "400" },
            [new StepCondition("alert", "nothing-for", new Dictionary<string, string> { ["days"] = "2" })]);
        var id = automations.Save(new Automation(0, "Min fuel run", true, false, [Step("refuel", "Min Base"), Step("refuel", "Min Station"), Step("crew-bus", "Min Base")]));
        automations.Save(new Automation(id, "Min fuel run", true, true, [Step("refuel", "Min Station"), Step("rendezvous", "Min Station"), Step("crew-bus", "Min Base")]));
        Assert.Throws<InvalidOperationException>(() => jobs.DeleteJob("crew-bus"));

        // A database made by another version is rebuilt, the player's own rows carried over.
        using (var connection = _db.Open())
        using (var cmd = connection.CreateCommand())
        {
            // As 0.3.28 first had them: Unload and Dock.
            cmd.CommandText = """
                PRAGMA foreign_keys = OFF;
                UPDATE automation_steps SET job_id = 'unload' WHERE position = 0;
                UPDATE automation_steps SET job_id = 'dock' WHERE position = 1;
                UPDATE app_meta SET value = 'old' WHERE key = 'fingerprint';
                """;
            cmd.ExecuteNonQuery();
        }
        TestDb.Release(_path);
        var again = new PlannerDatabase(_path);
        again.Initialize();
        again.ActiveSave = "Test";
        var kept = Assert.Single(new AutomationRepository(again).GetAll());
        Assert.True(kept.AskBeforeTrips);
        Assert.Equal(["refuel", "rendezvous", "crew-bus"], kept.Steps.Select(s => s.JobId));
        Assert.Equal("place", kept.Steps[0].Settings["to"]);
        Assert.Equal("400", kept.Steps[0].Settings["keepDv"]);
        Assert.Equal("2", kept.Steps[0].Conditions[0].Values["days"]);
        Assert.Equal(BuiltInJobs.All.Count + 1, new JobRepository(again).GetJobs().Count);
        Assert.Single(new JobRepository(again).GetNeeds(), n => n.JobId == "crew-bus");
        new AutomationRepository(again).Delete(kept.Id);
        Assert.Empty(new AutomationRepository(again).GetAll());
    }

    [Fact]
    public void Two_craft_pumped_at_once_are_read_each_with_its_own_job()
    {
        var stack = Core.Ksp.RefuelStack.Parse(
        [
            "STACK\tMin Station", "JOB\tSTSF-01\t0\t0\t900\t5\t0\t\t0", "JOB\tSTOT-01\t1\t400\t20\t0\t70\twaiting: Unload needs an engineer on duty at Min Station.\t1",
            "NOTE\tDone: Old is full.\tOld\t0\tFull\t1234.5", "BASE\t0\t0\t0.82\t100\t1\tits drills are switched off",
        ])!;
        Assert.False(stack.JobOf("STSF-01")!.Waiting);
        Assert.True(stack.JobOf("STOT-01")!.Waiting);
        Assert.Equal(("Full", 1234.5), (stack.Ended[0].Result, stack.Ended[0].Ut));
        Assert.Equal("Done: Old is full.", stack.NoteOf("Old"));
        Assert.Null(stack.NoteOf("STOT-01"));
        Assert.Equal("its drills are switched off", stack.Base!.Problems);
    }
}
