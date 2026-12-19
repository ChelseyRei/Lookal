using System.ComponentModel.DataAnnotations;
using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa task chat page (chat/index at chat/adminview)
public sealed class TaskChatVm
{
    public Guid RequestId { get; set; }
    public bool IsReadOnly { get; set; }
    public IReadOnlyList<MessageDto> Messages { get; set; } = Array.Empty<MessageDto>();
    public SendMessageVm NewMessage { get; set; } = new();
}

// viewmodel pra sa send message form (chat/send)
public sealed class SendMessageVm
{
    [Required]
    public Guid RequestId { get; set; }

    [Required(ErrorMessage = "Please enter a message.")]
    [StringLength(2000, ErrorMessage = "Message can be up to 2000 characters.")]
    [Display(Name = "Message")]
    public string Body { get; set; } = string.Empty;
}
