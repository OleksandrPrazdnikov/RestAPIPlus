using CatalogService.Api.Contracts;
using CatalogService.Api.Hypermedia;

namespace CatalogService.UnitTests.Api;

public class ApiLinksTests
{
    private readonly ApiLinks _links = new(majorVersion: 2);

    [Fact]
    public void Hrefs_StayOnTheVersionTheClientStartedWith()
    {
        Assert.Equal("/api/v2/products/5", _links.Product(5));
        Assert.Equal("/api/v2/categories/3", _links.Category(3));
        Assert.Equal("/api/v2/products?categoryId=3&page=2&pageSize=10", _links.Products(3, 2, 10));
        Assert.Equal("/api/v2/categories?page=2&pageSize=10", _links.Categories(2, 10));
    }

    [Fact]
    public void ForProduct_OffersReadUpdateDeleteAndTheOwningCategory()
    {
        var links = _links.ForProduct(new ProductResponse(5, "Mug", null, null, CategoryId: 3, Price: 1m, Amount: 1));

        Assert.Contains(links, l => l is { Rel: "self", Method: "GET", Href: "/api/v2/products/5" });
        Assert.Contains(links, l => l is { Rel: "update", Method: "PUT", Href: "/api/v2/products/5" });
        Assert.Contains(links, l => l is { Rel: "delete", Method: "DELETE", Href: "/api/v2/products/5" });
        Assert.Contains(links, l => l is { Rel: "category", Href: "/api/v2/categories/3" });
        Assert.Contains(links, l => l is { Rel: "properties", Method: "GET", Href: "/api/v2/products/5/properties" });
    }

    [Fact]
    public void ForCategory_LinksToParentOnlyWhenThereIsOne()
    {
        var root = _links.ForCategory(new CategoryResponse(1, "Root", null, null));
        var child = _links.ForCategory(new CategoryResponse(2, "Child", null, ParentId: 1));

        Assert.DoesNotContain(root, l => l.Rel == "parent");
        Assert.Contains(child, l => l is { Rel: "parent", Href: "/api/v2/categories/1" });
        Assert.Contains(child, l => l is { Rel: "products", Href: "/api/v2/products?categoryId=2" });
    }

    [Fact]
    public void ForProductPage_MiddlePage_HasPrevAndNext()
    {
        var links = _links.ForProductPage(categoryId: 3, page: 2, pageSize: 10, totalPages: 3);

        Assert.Contains(links, l => l is { Rel: "prev", Href: "/api/v2/products?categoryId=3&page=1&pageSize=10" });
        Assert.Contains(links, l => l is { Rel: "next", Href: "/api/v2/products?categoryId=3&page=3&pageSize=10" });
        Assert.Contains(links, l => l is { Rel: "last", Href: "/api/v2/products?categoryId=3&page=3&pageSize=10" });
    }

    [Fact]
    public void ForProductPage_SinglePage_HasNeitherPrevNorNext()
    {
        var links = _links.ForProductPage(categoryId: null, page: 1, pageSize: 20, totalPages: 1);

        Assert.DoesNotContain(links, l => l.Rel is "prev" or "next");
        Assert.Contains(links, l => l is { Rel: "self", Href: "/api/v2/products?page=1&pageSize=20" });
    }

    [Fact]
    public void ForProductPage_NoResults_LastPointsAtTheFirstPage()
    {
        var links = _links.ForProductPage(categoryId: null, page: 1, pageSize: 20, totalPages: 0);

        Assert.Contains(links, l => l is { Rel: "last", Href: "/api/v2/products?page=1&pageSize=20" });
    }
}
