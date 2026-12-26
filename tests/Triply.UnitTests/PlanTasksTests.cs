using Triply.Web.Client.Components;

namespace Triply.UnitTests;

public sealed class PlanTasksTests : BunitContext
{
    private static readonly DateOnly Today = new(2026, 11, 2);
    private static readonly PersonDto Ana = new("ana", "Ana");

    private IRenderedComponent<PlanTasks> RenderTasks(List<PlanTaskDto> tasks, params PersonDto[] people) => Render<PlanTasks>(p => p
        .Add(x => x.Tasks, tasks).Add(x => x.People, people).Add(x => x.MyUsername, "ana").Add(x => x.Today, Today));

    [Fact]
    public void Only_unfinished_tasks_past_the_due_date_are_late()
    {
        var cut = RenderTasks([
            new() { Text = "Passaporte", DueDate = Today.AddDays(-1) },
            new() { Text = "Seguro", DueDate = Today.AddDays(-1), Done = true },
            new() { Text = "Malas", DueDate = Today },
            new() { Text = "Sem prazo" },
        ], Ana);

        Assert.Contains("1 de 4 feitas · 1 atrasada", string.Join(' ', cut.Find(".muted.small").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Single(cut.FindAll("input.late"));
    }

    [Fact]
    public void A_task_gets_a_due_date_and_a_person()
    {
        var tasks = new List<PlanTaskDto> { new() { Text = "Passaporte" } };
        var cut = RenderTasks(tasks, Ana, new PersonDto("rui", "Rui"));

        cut.Find("input[type=date]").Change("2026-11-05");
        cut.Find("select").Change("rui");
        Assert.Equal((new DateOnly(2026, 11, 5), "rui"), (tasks[0].DueDate, tasks[0].AssignedTo));

        cut.Find("select").Change("");
        cut.Find("input[type=date]").Change("");
        Assert.Equal((null, null), (tasks[0].DueDate, tasks[0].AssignedTo));
    }

    [Fact]
    public void Alone_there_is_nobody_to_choose() => Assert.Empty(RenderTasks([new() { Text = "Malas" }], Ana).FindAll("select"));
}
