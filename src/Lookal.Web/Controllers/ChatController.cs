using Lookal.Web.Data;
using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// abstraction - ichatservice lng ung gamit dto, naka-enforce sa service ung participant-only at admin open-report rules
public sealed class ChatController : AuthenticatedControllerBase
{
    private readonly IChatService _chat;

    public ChatController(IChatService chat)
    {
        _chat = chat;
    }

    [HttpGet]
    public async Task<IActionResult> Index(Guid requestId, CancellationToken cancellationToken)
    {
        var result = await _chat.GetMessagesAsync(requestId, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
        {
            SetTempDataError(result.Errors);
            return RedirectToAction("Details", "Requests", new { id = requestId });
        }

        var vm = new TaskChatVm
        {
            RequestId = requestId,
            IsReadOnly = false,
            Messages = result.Value!,
            NewMessage = new SendMessageVm { RequestId = requestId }
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(SendMessageVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Please enter a valid message.";
            return RedirectToAction(nameof(Index), new { requestId = model.RequestId });
        }

        var result = await _chat.SendMessageAsync(
            CurrentUserId,
            new SendMessageDto(model.RequestId, model.Body),
            cancellationToken);

        if (!result.Succeeded)
            SetTempDataError(result.Errors);

        return RedirectToAction(nameof(Index), new { requestId = model.RequestId });
    }

    // admin read-only view, gagana lng pag may open report
    [HttpGet]
    [Authorize(Roles = DbInitializer.AdminRoleName)]
    public async Task<IActionResult> AdminView(Guid requestId, CancellationToken cancellationToken)
    {
        var result = await _chat.GetMessagesForAdminAsync(requestId, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
        {
            SetTempDataError(result.Errors);
            return RedirectToAction("Reports", "Admin");
        }

        var vm = new TaskChatVm
        {
            RequestId = requestId,
            IsReadOnly = true,
            Messages = result.Value!
        };

        return View("Index", vm);
    }
}
