using System.Reflection;
using System.Security.Claims;
using Lookal.Tests.Helpers;
using Lookal.Web.Controllers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Moderation;
using Lookal.Web.Services.Validation;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using NUnit.Framework;

namespace Lookal.Tests.Controllers;

// security & contract tests pra sa lahat ng mvc controllers (anti-forgery, authorize/admin roles, currentverificationstatus, helper tabs, at verificationfile)
[TestFixture]
public class ControllerSecurityAndContractTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);

    private static void AttachAuthenticatedUser(Controller controller, Guid userId, bool isAdmin = false)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString())
        };
        if (isAdmin)
            claims.Add(new Claim(ClaimTypes.Role, DbInitializer.AdminRoleName));

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"))
        };

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };
    }

    [Test]
    public void AllHttpPostControllerActions_EnforceValidateAntiForgeryToken()
    {
        var controllerTypes = typeof(AuthenticatedControllerBase).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && typeof(Controller).IsAssignableFrom(t))
            .ToList();

        Assert.That(controllerTypes, Is.Not.Empty);

        var unprotectedPosts = new List<string>();

        foreach (var controller in controllerTypes)
        {
            var classHasAntiforgery = controller.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>(inherit: true) is not null
                || controller.GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>(inherit: true) is not null;

            var postMethods = controller
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttribute<HttpPostAttribute>() is not null);

            foreach (var method in postMethods)
            {
                var methodHasAntiforgery = classHasAntiforgery
                    || method.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() is not null;

                if (!methodHasAntiforgery)
                    unprotectedPosts.Add($"{controller.Name}.{method.Name}");
            }
        }

        Assert.That(unprotectedPosts, Is.Empty, "Missing [ValidateAntiForgeryToken] on POST actions.");
    }

    [Test]
    public void AdminEndpoints_RequireAdminRoleAttribute()
    {
        var adminClassAuth = typeof(AdminController)
            .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .FirstOrDefault(a => a.Roles == DbInitializer.AdminRoleName);
        Assert.That(adminClassAuth, Is.Not.Null);

        var communityAdminMethods = new[]
        {
            typeof(CommunitiesController).GetMethod(nameof(CommunitiesController.Create), Type.EmptyTypes)!,
            typeof(CommunitiesController).GetMethod(nameof(CommunitiesController.Edit), [typeof(Guid), typeof(CancellationToken)])!,
            typeof(CommunitiesController).GetMethod(nameof(CommunitiesController.ToggleActive))!
        };

        foreach (var method in communityAdminMethods)
        {
            var hasAdminRole = method
                .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
                .Any(a => a.Roles == DbInitializer.AdminRoleName);
            Assert.That(hasAdminRole, Is.True, $"Missing Admin role on CommunitiesController.{method.Name}");
        }

        var chatHasAdmin = typeof(ChatController)
            .GetMethod(nameof(ChatController.AdminView))!
            .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Any(a => a.Roles == DbInitializer.AdminRoleName);

        var txHasAdmin = typeof(TransactionsController)
            .GetMethod(nameof(TransactionsController.AdminHistory))!
            .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Any(a => a.Roles == DbInitializer.AdminRoleName);

        Assert.That(chatHasAdmin, Is.True);
        Assert.That(txHasAdmin, Is.True);
    }

    [Test]
    public async Task RequestsController_IndexAndMyTasks_PopulateCurrentVerificationStatusAdminFeedAndHelperHistoryTabs()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var commA = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var commB = new Community("Kapitolyo", 14.57, 121.06, 2.0, "KAP-01", BaseUtc);

        var pendingUser = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171111111", PhoneNumber = "+639171111111", FullName = "Pending Helper", CommunityId = commA.Id, VerificationStatus = VerificationStatus.Pending, DateOfBirth = new DateOnly(1996, 1, 1) };
        var helper = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639172222222", PhoneNumber = "+639172222222", FullName = "Verified Helper", CommunityId = commA.Id, VerificationStatus = VerificationStatus.Verified, DateOfBirth = new DateOnly(1995, 1, 1) };
        var admin = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639170000001", PhoneNumber = "+639170000001", FullName = "Admin", CommunityId = null, VerificationStatus = VerificationStatus.Verified, DateOfBirth = new DateOnly(1990, 1, 1) };

        var openA = new ErrandRequest(pendingUser.Id, commA.Id, "Open A", "Desc", RequestCategory.Groceries, 14.60, 120.99, BaseUtc.AddHours(2), 40m, createdAtUtc: BaseUtc);
        var openB = new ErrandRequest(pendingUser.Id, commB.Id, "Open B", "Desc", RequestCategory.Medicine, 14.58, 121.06, BaseUtc.AddHours(3), 90m, createdAtUtc: BaseUtc);

        var completedTask = new ErrandRequest(pendingUser.Id, commA.Id, "Completed Task", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(4), 60m, createdAtUtc: BaseUtc);
        completedTask.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(1));
        completedTask.ConfirmHelper(pendingUser.Id, BaseUtc.AddMinutes(2));
        completedTask.StartTask(helper.Id);
        completedTask.MarkDelivered(helper.Id, BaseUtc.AddMinutes(10));
        completedTask.ConfirmDelivery(pendingUser.Id);
        completedTask.MarkPaid();
        completedTask.Complete(BaseUtc.AddMinutes(15));
        db.Set<Rating>().Add(new Rating(completedTask.Id, helper.Id, pendingUser.Id, 5, "Done", BaseUtc.AddMinutes(16)));

        db.Set<Community>().AddRange(commA, commB);
        db.Users.AddRange(pendingUser, helper, admin);
        db.Set<ErrandRequest>().AddRange(openA, openB, completedTask);
        await db.SaveChangesAsync();

        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(20));
        var reqService = new RequestService(db, new RequestValidator(Array.Empty<ITaskValidationRule>(), clock), clock);

        // act
        var userController = new RequestsController(reqService);
        AttachAuthenticatedUser(userController, pendingUser.Id, isAdmin: false);
        var userFeedResult = (ViewResult)await userController.Index(null, "fee", CancellationToken.None);
        var userFeedVm = (RequestFeedVm)userFeedResult.Model!;

        var adminController = new RequestsController(reqService);
        AttachAuthenticatedUser(adminController, admin.Id, isAdmin: true);
        var adminFeedResult = (ViewResult)await adminController.Index(null, "fee", CancellationToken.None);
        var adminFeedVm = (RequestFeedVm)adminFeedResult.Model!;

        var helperController = new RequestsController(reqService);
        AttachAuthenticatedUser(helperController, helper.Id, isAdmin: false);
        var historyResult = (ViewResult)await helperController.MyTasks("history", CancellationToken.None);
        var historyVm = (RequestListVm)historyResult.Model!;

        // assert
        Assert.That(userFeedVm.CurrentVerificationStatus, Is.EqualTo(VerificationStatus.Pending));
        Assert.That(userFeedVm.ShowVerificationBanner, Is.True);
        Assert.That(userFeedVm.Requests, Has.Count.EqualTo(1));

        Assert.That(adminFeedVm.ShowVerificationBanner, Is.False);
        Assert.That(adminFeedVm.Requests, Has.Count.EqualTo(2));

        Assert.That(historyVm.ActiveTab, Is.EqualTo("history"));
        Assert.That(historyVm.Requests.Select(r => r.Id), Is.EqualTo(new[] { completedTask.Id }));
    }

    [Test]
    public async Task AdminController_VerificationFile_StreamsPrivateFileWithSecurityHeadersAndRejectsInvalidKind()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var storage = new InMemoryFileStorageService();
        byte[] jpgBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x11];
        var savedIdPath = await storage.SavePrivateFileAsync("verifications", ".jpg", jpgBytes);
        var savedSelfiePath = await storage.SavePrivateFileAsync("verifications", ".png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var applicant = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639175556666",
            PhoneNumber = "+639175556666",
            FullName = "Applicant Helper",
            DateOfBirth = new DateOnly(1996, 2, 2),
            VerificationStatus = VerificationStatus.Pending
        };
        var submission = new VerificationSubmission(applicant.Id, savedIdPath, savedSelfiePath, BaseUtc);
        db.Users.Add(applicant);
        db.Set<VerificationSubmission>().Add(submission);
        await db.SaveChangesAsync();

        var adminService = new AdminService(
            db,
            [new DismissModerationHandler(), new WarnModerationHandler(db), new SuspendModerationHandler(db), new RemoveModerationHandler(db)],
            new FixedTimeProvider(BaseUtc));

        var controller = new AdminController(adminService, storage);
        AttachAuthenticatedUser(controller, Guid.NewGuid(), isAdmin: true);

        // act
        var badKind = await controller.VerificationFile(submission.Id, "passport", CancellationToken.None);
        var validFile = await controller.VerificationFile(submission.Id, "id", CancellationToken.None);

        // assert
        Assert.That(badKind, Is.TypeOf<BadRequestResult>());
        Assert.That(validFile, Is.TypeOf<FileContentResult>());

        var fileRes = (FileContentResult)validFile;
        Assert.That(fileRes.ContentType, Is.EqualTo("image/jpeg"));
        Assert.That(fileRes.FileContents, Is.EqualTo(jpgBytes));
        Assert.That(controller.Response.Headers.CacheControl.ToString(), Does.Contain("no-store"));
        Assert.That(controller.Response.Headers["X-Content-Type-Options"].ToString(), Is.EqualTo("nosniff"));
    }

    [Test]
    public async Task RatingsController_Reputation_ReturnsNotFoundForMissingOrOutOfCommunityUser()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var viewer = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171111111", PhoneNumber = "+639171111111", FullName = "Viewer", CommunityId = Guid.NewGuid(), DateOfBirth = new DateOnly(1995, 1, 1) };
        var stranger = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639172222222", PhoneNumber = "+639172222222", FullName = "Stranger", CommunityId = Guid.NewGuid(), DateOfBirth = new DateOnly(1995, 1, 1) };
        db.Users.AddRange(viewer, stranger);
        await db.SaveChangesAsync();

        var controller = new RatingsController(new RatingService(db, new FixedTimeProvider(BaseUtc)));
        AttachAuthenticatedUser(controller, viewer.Id, isAdmin: false);

        // act
        var missingRes = await controller.Reputation(Guid.NewGuid(), CancellationToken.None);
        var strangerRes = await controller.Reputation(stranger.Id, CancellationToken.None);
        var ownRes = await controller.Reputation(null, CancellationToken.None);

        // assert
        Assert.That(missingRes, Is.TypeOf<NotFoundResult>());
        Assert.That(strangerRes, Is.TypeOf<NotFoundResult>());
        Assert.That(ownRes, Is.TypeOf<ViewResult>());
    }

    [Test]
    public async Task AdminController_VerificationImage_DelegatesIdenticallyToVerificationFile()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var storage = new InMemoryFileStorageService();
        byte[] pngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        var savedIdPath = await storage.SavePrivateFileAsync("verifications", ".jpg", [0xFF, 0xD8, 0xFF, 0xE0]);
        var savedSelfiePath = await storage.SavePrivateFileAsync("verifications", ".png", pngBytes);

        var applicant = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639175557777",
            PhoneNumber = "+639175557777",
            FullName = "Applicant Helper",
            DateOfBirth = new DateOnly(1996, 2, 2),
            VerificationStatus = VerificationStatus.Pending
        };
        var submission = new VerificationSubmission(applicant.Id, savedIdPath, savedSelfiePath, BaseUtc);
        db.Users.Add(applicant);
        db.Set<VerificationSubmission>().Add(submission);
        await db.SaveChangesAsync();

        var adminService = new AdminService(
            db,
            [new DismissModerationHandler(), new WarnModerationHandler(db), new SuspendModerationHandler(db), new RemoveModerationHandler(db)],
            new FixedTimeProvider(BaseUtc));

        var controller = new AdminController(adminService, storage);
        AttachAuthenticatedUser(controller, Guid.NewGuid(), isAdmin: true);

        // act
        var badKind = await controller.VerificationImage(submission.Id, "invalid", CancellationToken.None);
        var validImage = await controller.VerificationImage(submission.Id, "selfie", CancellationToken.None);

        // assert
        Assert.That(badKind, Is.TypeOf<BadRequestResult>());
        Assert.That(validImage, Is.TypeOf<FileContentResult>());

        var fileRes = (FileContentResult)validImage;
        Assert.That(fileRes.ContentType, Is.EqualTo("image/png"));
        Assert.That(fileRes.FileContents, Is.EqualTo(pngBytes));
        Assert.That(controller.Response.Headers.CacheControl.ToString(), Does.Contain("no-store"));
        Assert.That(controller.Response.Headers["X-Content-Type-Options"].ToString(), Is.EqualTo("nosniff"));
    }

    [Test]
    public void AccountController_AccessDenied_RedirectsAuthenticatedToFeedAndUnauthenticatedToLogin()
    {
        // arrange
        var authController = new AccountController(null!, null!, null!, null!, null!);
        AttachAuthenticatedUser(authController, Guid.NewGuid(), isAdmin: false);
        authController.TempData = new TempDataDictionary(authController.HttpContext, new InMemoryTempDataProvider());

        var anonController = new AccountController(null!, null!, null!, null!, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        anonController.TempData = new TempDataDictionary(anonController.HttpContext, new InMemoryTempDataProvider());

        // act
        var authResult = authController.AccessDenied() as RedirectToActionResult;
        var anonResult = anonController.AccessDenied() as RedirectToActionResult;

        // assert
        Assert.That(authResult, Is.Not.Null);
        Assert.That(authResult!.ActionName, Is.EqualTo("Index"));
        Assert.That(authResult.ControllerName, Is.EqualTo("Requests"));
        Assert.That(authController.TempData["Error"], Is.EqualTo("You do not have permission to access that page."));

        Assert.That(anonResult, Is.Not.Null);
        Assert.That(anonResult!.ActionName, Is.EqualTo(nameof(AccountController.Login)));
    }

    private sealed class InMemoryTempDataProvider : ITempDataProvider
    {
        private readonly Dictionary<string, object?> _store = new();
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>(_store);
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values)
        {
            _store.Clear();
            foreach (var kv in values)
                _store[kv.Key] = kv.Value;
        }
    }
}
