using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace Testalume.Infrastructure.Api;

/// <summary>O MVC só valida o tipo declarado; este atributo aplica também as regras do tipo recebido.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class ValidateRuntimeTypeAttribute : Attribute, IModelValidator
{
    public IEnumerable<ModelValidationResult> Validate(ModelValidationContext context)
    {
        var action = context.ActionContext;
        var state = new ModelStateDictionary();
        action.HttpContext.RequestServices.GetRequiredService<IObjectModelValidator>().Validate(
            new ActionContext(action.HttpContext, action.RouteData, action.ActionDescriptor, state),
            validationState: null,
            prefix: string.Empty,
            context.Model);
        return state.SelectMany(entry => entry.Value!.Errors, (entry, error) => new ModelValidationResult(entry.Key, error.ErrorMessage));
    }
}
