using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ApiCommon;

/// <summary>
/// Validation attributes on the parameters of a record constructor (<c>record R([StringLength(50)] string Name)</c>) are
/// enforced by MVC but ignored by the OpenAPI generator, which only reads attributes on properties. This copies the
/// length and range limits into the schema so that the documents state them.
/// </summary>
internal sealed class ConstructorParameterAnnotationsTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.JsonPropertyInfo is not { } property
            || property.AttributeProvider is not PropertyInfo member
            || member.DeclaringType is not { } type)
        {
            return Task.CompletedTask;
        }

        var parameter = type.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .FirstOrDefault(p => string.Equals(p.Name, member.Name, StringComparison.Ordinal) && p.ParameterType == member.PropertyType);
        if (parameter is null)
        {
            return Task.CompletedTask;
        }

        foreach (var attribute in parameter.GetCustomAttributes(inherit: true))
        {
            switch (attribute)
            {
                case StringLengthAttribute length:
                    schema.MaxLength = length.MaximumLength;
                    if (length.MinimumLength > 0)
                    {
                        schema.MinLength = length.MinimumLength;
                    }

                    break;
                case MaxLengthAttribute max:
                    schema.MaxLength = max.Length;
                    break;
                case MinLengthAttribute min:
                    schema.MinLength = min.Length;
                    break;
                case RangeAttribute range:
                    schema.Minimum = Convert.ToString(range.Minimum, CultureInfo.InvariantCulture);
                    schema.Maximum = Convert.ToString(range.Maximum, CultureInfo.InvariantCulture);
                    break;
                default:
                    break;
            }
        }

        return Task.CompletedTask;
    }
}
