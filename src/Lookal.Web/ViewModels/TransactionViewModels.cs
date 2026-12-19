using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa sariling payment history ng user at admin read-only history (transactions/history at adminhistory)
public sealed class TransactionHistoryVm
{
    public bool IsAdminView { get; set; }
    public IReadOnlyList<TransactionDto> Transactions { get; set; } = Array.Empty<TransactionDto>();
}
