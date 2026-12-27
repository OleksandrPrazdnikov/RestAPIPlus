using ApiCommon;

namespace CatalogService.Api.GraphQL;

internal sealed class CategoryType : ObjectType<CategoryNode>
{
    protected override void Configure(IObjectTypeDescriptor<CategoryNode> descriptor)
    {
        descriptor.Name("Category").Description("A category of the catalog. Categories form a tree through parentId.");
        descriptor.Field(c => c.Version).Description("Grows with every change; pass it as expectedVersion to change the category safely.");
    }
}

internal sealed class ProductType : ObjectType<ProductNode>
{
    protected override void Configure(IObjectTypeDescriptor<ProductNode> descriptor)
    {
        descriptor.Name("Product").Description("A product of the catalog.");
        descriptor.Field(p => p.Description).Description("Free text that may contain HTML; sanitize it before rendering.");
        descriptor.Field(p => p.Version).Description("Grows with every change; pass it as expectedVersion to change the product safely.");

        // Always read from the database, even when the query does not ask for it: the category field needs it.
        descriptor.Field(p => p.CategoryId).IsProjected(true);

        // The category of every product of a page is loaded by one batched query (no 1+N).
        descriptor.Field("category")
            .Type<NonNullType<CategoryType>>()
            .Description("The category of the product.")
            .Resolve(async context =>
            {
                var product = context.Parent<ProductNode>();
                return await context.DataLoader<CategoryByIdDataLoader>().LoadAsync(product.CategoryId, context.RequestAborted);
            });
    }
}

/// <summary>Who may use the GraphQL API: the policies of the REST API (see <see cref="Policies"/>).</summary>
internal static class GraphQLPolicies
{
    /// <summary>Changing the catalog: the admin role only, as the REST endpoints.</summary>
    public const string Change = Policies.AdminOnly;
}
