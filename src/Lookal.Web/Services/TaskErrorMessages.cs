namespace Lookal.Web.Services;

// mga error message constants pra sa tasks, helper rules, at moderation (hiwalay sa errormessages.cs ng teammates pra wla conflict)
public static class TaskErrorMessages
{
    public const string E201 = "Please choose a deadline at least 30 minutes from now.";
    public const string E202 = "The minimum fee is ₱20.";
    public const string E203 = "This item cannot be requested on Lookal.";

    public const string E301 = "Verify your ID to accept requests.";
    public const string E302 = "Finish a current task before accepting another.";
    public const string E303 = "This request is no longer available.";

    public const string E401 = "Please upload a JPG or PNG under 5 MB.";
    public const string E501 = "Your account is suspended. Contact support.";
}
