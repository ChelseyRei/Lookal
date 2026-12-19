using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// abstraction - itransactionservice lng ung gamit dto pra sa cash payment confirmation at payment history
public sealed class TransactionsController : AuthenticatedControllerBase
{
    private readonly ITransactionService _transactions;

    public TransactionsController(ITransactionService transactions)
    {
        _transactions = transactions;
    }

    // post: /transactions/confirmpayment/{requestId} - requester o helper magcconfirm ng cash payment
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmPayment(Guid requestId, CancellationToken cancellationToken)
    {
        var result = await _transactions.ConfirmCashPaymentAsync(requestId, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
        {
            SetTempDataError(result.Errors);
        }
        else
        {
            TempData["Success"] = result.Value!.IsFullyConfirmed
                ? "Payment confirmed by both parties. You can now rate each other."
                : "Your payment confirmation was recorded. Waiting for the other party.";
        }

        return RedirectToAction("Details", "Requests", new { id = requestId });
    }

    // get: /transactions/history - sariling payment history lng ng logged-in user
    [HttpGet]
    public async Task<IActionResult> History(CancellationToken cancellationToken)
    {
        var items = await _transactions.GetUserPaymentHistoryAsync(CurrentUserId, cancellationToken);
        return View(new TransactionHistoryVm
        {
            IsAdminView = false,
            Transactions = items
        });
    }

    // get: /transactions/adminhistory - admin read-only view ng lahat ng transactions sa buong system
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> AdminHistory(CancellationToken cancellationToken)
    {
        var items = await _transactions.GetAllPaymentHistoryForAdminAsync(cancellationToken);
        return View("History", new TransactionHistoryVm
        {
            IsAdminView = true,
            Transactions = items
        });
    }
}
