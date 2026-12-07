using FluentValidation;
using Pitchdex.Application.Common;
using Pitchdex.Application.Outreach;
using Pitchdex.Domain.Workspaces;

namespace Pitchdex.Application.Workspaces;

/// <summary>
/// The footer Pitchdex adds to every campaign email: the founder's postal address, then the
/// opt-out line. Only the address can change; the opt-out line is always there.
/// </summary>
/// <param name="PostalAddress">Empty until the founder adds one.</param>
/// <param name="OptOutPrompt">The words before the opt-out link, as investors see them.</param>
public sealed record EmailFooterDto(string? PostalAddress, string OptOutPrompt)
{
    public static EmailFooterDto From(Workspace workspace) => new(workspace.PostalAddress, OptOutFooter.Prompt);
}

public sealed record UpdateEmailFooterCommand(string? PostalAddress);

public sealed class UpdateEmailFooterValidator : AbstractValidator<UpdateEmailFooterCommand>
{
    public const int MaxAddressLength = 300;

    public UpdateEmailFooterValidator()
    {
        RuleFor(c => c.PostalAddress).MaximumLength(MaxAddressLength);
    }
}

public sealed class GetEmailFooterHandler(IAppDbContext db, WorkspaceContext workspace)
{
    public async Task<EmailFooterDto> Handle(CancellationToken ct) =>
        EmailFooterDto.From(await CurrentWorkspace.LoadAsync(db, workspace, ct));
}

public sealed class UpdateEmailFooterHandler(IAppDbContext db, WorkspaceContext workspace)
{
    public async Task<EmailFooterDto> Handle(UpdateEmailFooterCommand command, CancellationToken ct)
    {
        var current = await CurrentWorkspace.LoadAsync(db, workspace, ct);

        // Kept as typed, over several lines if that's how it was written; emails show it on one.
        var address = command.PostalAddress?.Trim().ReplaceLineEndings("\n");
        current.PostalAddress = string.IsNullOrEmpty(address) ? null : address;

        await db.SaveChangesAsync(ct);
        return EmailFooterDto.From(current);
    }
}
