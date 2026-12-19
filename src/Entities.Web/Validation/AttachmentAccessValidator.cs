#if NETCOREAPP3_1_OR_GREATER
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.Web.Attachments.Abstractions;

namespace Regira.Entities.Web.Validation;

/// <summary>
/// Warns for an <see cref="AttachmentControllerBase"/> subclass that does not override <c>CanAccess</c>: its shared
/// <c>attachments/{id}</c> routes refuse every request until it supplies the app's rule. A warning, never an error.
/// Registered with the controller checks.
/// </summary>
internal sealed class AttachmentAccessValidator(ApplicationPartManager? partManager = null) : IEntityRegistrationValidator
{
    public IEnumerable<EntityValidationIssue> Validate(EntityValidationContext context)
    {
        if (partManager == null)
        {
            yield break;
        }

        var feature = new ControllerFeature();
        partManager.PopulateFeature(feature);
        var undecided = feature.Controllers
            .Where(controller => typeof(AttachmentControllerBase).IsAssignableFrom(controller) && !AttachmentControllerBase.SuppliesRule(controller))
            .Select(controller => controller.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        if (undecided.Count == 0)
        {
            yield break;
        }

        yield return new EntityValidationIssue(EntityValidationSeverity.Warning,
            $"{string.Join(", ", undecided)} derive{(undecided.Count == 1 ? "s" : "")} from AttachmentControllerBase without overriding " +
            "CanAccess(attachment, access), so its shared attachment routes refuse every request: GET and PUT attachments/{id} " +
            "answer 404 and POST attachments 403. ACTION: override CanAccess with the app's rule (FindLinks(attachment.Id) lists " +
            "the owners that link the file; check each through the owner's own entity service), or serve files through the " +
            "owner-scoped routes (EntityAttachmentControllerBase<TLink>, or MapEntityEndpoints()) and remove the controller. " +
            "See attachments → The shared attachment routes.");
    }
}
#endif
