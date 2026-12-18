using System.Text.RegularExpressions;

namespace Lookal.Web.Services.Validation;

// polymorphism - concrete implementation ng itaskvalidationrule pra sa e-203 (bawal na items sa lookal)
public sealed class ProhibitedItemRule : ITaskValidationRule
{
    // regex na naka word-boundary (\b) pra iwas false positive sa normal na words, case-insensitive din
    private static readonly Regex ProhibitedPattern = new(
        @"\b(" +
        @"firearms?|guns?|pistols?|rifles?|ammunition|bullets?|weapons?|knives|switchblades?|tasers?|" +
        @"explosives?|fireworks?|firecrackers?|grenades?|dynamite|" +
        @"illegal\s+drugs?|shabu|meth(?:amphetamine)?|cocaine|heroin|marijuana|cannabis|weed|ecstasy|fentanyl|" +
        @"alcohol|liquor|whiskey|whisky|vodka|tequila|brandy|rum|gin|beer|wine|" +
        @"cigarettes?|tobacco|vapes?|e-?cigarettes?|nicotine|" +
        @"stolen|counterfeit|fake\s+id|forged\s+documents?|" +
        @"live\s+animals?|hazardous\s+chemicals?|flammable\s+fuel|gasoline|" +
        @"atm\s+card|bank\s+card|pin\s+number|cash\s+pickup" +
        @")\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public TaskValidationError? Validate(CreateRequestDto request, DateTime utcNow)
    {
        var combined = $"{request.Title} {request.Description}";

        if (ProhibitedPattern.IsMatch(combined))
        {
            return new TaskValidationError(
                "E-203",
                nameof(CreateRequestDto.Description),
                TaskErrorMessages.E203);
        }

        return null;
    }
}
