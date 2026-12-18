using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Validation;
using NUnit.Framework;

namespace Lookal.Tests.Validation;

// nunit tests pra sa polymorphic validation rules gamit ung arrange-act-assert (aaa) pattern
[TestFixture]
public class TaskValidationRuleTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static CreateRequestDto CreateValidDto(
        string title = "Grocery run",
        string description = "Buy 2 kg rice and fresh vegetables from the market",
        DateTime? deadlineUtc = null,
        decimal fee = 50.00m) =>
        new(
            Title: title,
            Description: description,
            Category: RequestCategory.Groceries,
            Lat: 14.5995,
            Lng: 120.9842,
            DeadlineUtc: deadlineUtc ?? FixedUtcNow.AddMinutes(45),
            Fee: fee,
            ItemBudget: 300.00m,
            ExactAddress: "123 Mabini St., Brgy. San Isidro");

    // ---------- boundary tests ng deadlinerule (e-201: 29 mins vs 30 mins) ----------

    [Test]
    public void DeadlineRule_WhenDeadlineIs29MinutesAhead_ReturnsE201Error()
    {
        // arrange - set up ng rule at request na 29 mins ahead lng ung deadline
        var rule = new DeadlineRule();
        var dto = CreateValidDto(deadlineUtc: FixedUtcNow.AddMinutes(29));

        // act - patakbuhin ung validation
        var error = rule.Validate(dto, FixedUtcNow);

        // assert - dapat magbalik ng e-201 error
        Assert.That(error, Is.Not.Null);
        Assert.That(error!.Code, Is.EqualTo("E-201"));
        Assert.That(error.Message, Is.EqualTo(TaskErrorMessages.E201));
    }

    [Test]
    public void DeadlineRule_WhenDeadlineIs29Minutes59SecondsAhead_ReturnsE201Error()
    {
        // arrange
        var rule = new DeadlineRule();
        var dto = CreateValidDto(deadlineUtc: FixedUtcNow.AddMinutes(29).AddSeconds(59));

        // act
        var error = rule.Validate(dto, FixedUtcNow);

        // assert
        Assert.That(error, Is.Not.Null);
        Assert.That(error!.Code, Is.EqualTo("E-201"));
    }

    [Test]
    public void DeadlineRule_WhenDeadlineIsExactly30MinutesAhead_PassesValidation()
    {
        // arrange
        var rule = new DeadlineRule();
        var dto = CreateValidDto(deadlineUtc: FixedUtcNow.AddMinutes(30));

        // act
        var error = rule.Validate(dto, FixedUtcNow);

        // assert - exact 30 mins dapat pasado na (null ung error)
        Assert.That(error, Is.Null);
    }

    // ---------- boundary tests ng minimumfeerule (e-202: 19.99 vs 20.00) ----------

    [Test]
    public void MinimumFeeRule_WhenFeeIs19Point99_ReturnsE202Error()
    {
        // arrange
        var rule = new MinimumFeeRule();
        var dto = CreateValidDto(fee: 19.99m);

        // act
        var error = rule.Validate(dto, FixedUtcNow);

        // assert
        Assert.That(error, Is.Not.Null);
        Assert.That(error!.Code, Is.EqualTo("E-202"));
        Assert.That(error.Message, Is.EqualTo(TaskErrorMessages.E202));
    }

    [Test]
    public void MinimumFeeRule_WhenFeeIsExactly20Point00_PassesValidation()
    {
        // arrange
        var rule = new MinimumFeeRule();
        var dto = CreateValidDto(fee: 20.00m);

        // act
        var error = rule.Validate(dto, FixedUtcNow);

        // assert
        Assert.That(error, Is.Null);
    }

    // ---------- tests ng prohibiteditemrule (e-203: bawal na items vs normal errands) ----------

    [TestCase("Pick up liquor", "One bottle of whiskey from the convenience store")]
    [TestCase("Urgent delivery", "Please buy two packs of cigarettes and a vape pod")]
    [TestCase("Special package", "Deliver shabu to the gate")]
    [TestCase("Hardware pickup", "Collect ammunition and a firearm case")]
    [TestCase("Bank errand", "Use my ATM card to withdraw cash at the mall")]
    public void ProhibitedItemRule_WhenRequestContainsProhibitedItem_ReturnsE203Error(
        string title,
        string description)
    {
        // arrange
        var rule = new ProhibitedItemRule();
        var dto = CreateValidDto(title: title, description: description);

        // act
        var error = rule.Validate(dto, FixedUtcNow);

        // assert
        Assert.That(error, Is.Not.Null);
        Assert.That(error!.Code, Is.EqualTo("E-203"));
        Assert.That(error.Message, Is.EqualTo(TaskErrorMessages.E203));
    }

    [TestCase("Pick up prescription", "Collect maintenance medicine from Mercury Drug")]
    [TestCase("Grocery run", "Buy 5 kg rice, eggs, bananas, and bottled water")]
    [TestCase("Document drop-off", "Deliver printed barangay clearance forms")]
    public void ProhibitedItemRule_WhenRequestContainsAllowedItem_PassesValidation(
        string title,
        string description)
    {
        // arrange
        var rule = new ProhibitedItemRule();
        var dto = CreateValidDto(title: title, description: description);

        // act
        var error = rule.Validate(dto, FixedUtcNow);

        // assert
        Assert.That(error, Is.Null);
    }

    // ---------- polymorphism tests ng requestvalidator (pinagsasama lahat ng rules) ----------

    [Test]
    public void RequestValidator_WhenMultipleRulesFail_AggregatesAllErrorsPolymorphically()
    {
        // arrange - pinapasa lahat ng rules as itaskvalidationrule[] (polymorphism)
        ITaskValidationRule[] rules =
        [
            new DeadlineRule(),
            new MinimumFeeRule(),
            new ProhibitedItemRule()
        ];
        var validator = new RequestValidator(rules, new FixedTimeProvider(FixedUtcNow));
        var invalidDto = CreateValidDto(
            title: "Buy beer",
            description: "Quick alcohol pickup",
            deadlineUtc: FixedUtcNow.AddMinutes(15),
            fee: 10.00m);

        // act
        var errors = validator.Validate(invalidDto);

        // assert - dapat makolekta lahat ng 3 errors nang sabay
        Assert.That(errors, Has.Count.EqualTo(3));
        Assert.That(errors.Select(e => e.Code), Is.EquivalentTo(new[] { "E-201", "E-202", "E-203" }));
    }

    [Test]
    public void RequestValidator_WhenAllRulesPass_ReturnsEmptyErrorList()
    {
        // arrange
        ITaskValidationRule[] rules =
        [
            new DeadlineRule(),
            new MinimumFeeRule(),
            new ProhibitedItemRule()
        ];
        var validator = new RequestValidator(rules, new FixedTimeProvider(FixedUtcNow));
        var validDto = CreateValidDto(
            deadlineUtc: FixedUtcNow.AddMinutes(30),
            fee: 20.00m);

        // act
        var errors = validator.Validate(validDto);

        // assert
        Assert.That(errors, Is.Empty);
    }
}
