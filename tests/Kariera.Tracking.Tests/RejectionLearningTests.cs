using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Tracking.Tests;

public class RejectionLearningTests
{
    private static OfferEvaluation Evaluation(params RequirementMatch[] requirements) =>
        new("offer-1", 40, requirements, [], 0.8);

    [Fact]
    public void Unmet_requirements_become_the_what_was_missing_list_in_order()
    {
        var evaluation = Evaluation(
            new RequirementMatch(Synthetic.Text("req.excelShort"), MatchState.Missing, null, null),
            new RequirementMatch(Synthetic.Text("req.pythonShort"), MatchState.Met, "f1", "Python"),
            new RequirementMatch(Synthetic.Text("req.license"), MatchState.Unknown, null, null));

        var items = RejectionLearning.WhatWasMissing(evaluation, null);

        items.Select(i => (i.Text, i.Source)).ShouldBe(
        [
            (Synthetic.Text("req.excelShort"), MissingSource.OfferRequirement),
            (Synthetic.Text("req.license"), MissingSource.NotVerified),
        ]);
    }

    [Fact]
    public void Note_lines_are_added_unless_they_name_a_requirement_already_listed()
    {
        var evaluation = Evaluation(new RequirementMatch(Synthetic.Text("req.excelReports"), MatchState.Missing, null, null));

        var items = RejectionLearning.WhatWasMissing(evaluation, Synthetic.Text("note.rejection"));

        items.Select(i => i.Source).ShouldBe(
        [
            MissingSource.OfferRequirement,
            MissingSource.UserNote,
            MissingSource.UserNote,
        ]);
        items[1].Text.ShouldBe(Synthetic.Text("note.certificate"));
        items[2].Text.ShouldBe(Synthetic.Text("note.deadline"));
    }

    [Fact]
    public void Duplicate_and_blank_entries_are_dropped()
    {
        var evaluation = Evaluation(new RequirementMatch(Synthetic.Text("req.sqlShort"), MatchState.Missing, null, null));

        var items = RejectionLearning.WhatWasMissing(evaluation, "  \n ; ");

        items.Count.ShouldBe(1);
    }

    [Fact]
    public void Long_note_lines_are_clipped_and_the_number_of_note_items_is_capped()
    {
        var note = string.Join('\n', Enumerable.Range(1, 30).Select(i => Synthetic.Text("note.reasonPrefix") + i + " " + new string('x', 400)));

        var items = RejectionLearning.WhatWasMissing(Evaluation(), note);

        items.Count.ShouldBe(RejectionLearning.MaxNoteItems);
        items.All(i => i.Text.Length <= RejectionLearning.MaxItemLength).ShouldBeTrue();
    }
}
