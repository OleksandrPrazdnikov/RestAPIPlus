using CatalogService.Domain.Exceptions;

namespace CatalogService.Domain.Entities;

public sealed class Category
{
    public const int NameMaxLength = Rules.NameMaxLength;

    // Required by EF Core to materialize the entity.
    private Category()
    {
        Name = string.Empty;
    }

    public Category(string name, Uri? image, int? parentId)
        : this()
    {
        Apply(name, image, parentId);
    }

    public int Id { get; private set; }

    public string Name { get; private set; }

    public Uri? Image { get; private set; }

    /// <summary>Parent category, referenced by id because categories are aggregates of their own.</summary>
    public int? ParentId { get; private set; }

    /// <summary>Starts at 0 and grows with every update; it detects that someone else changed the category in the meantime.</summary>
    public int Version { get; private set; }

    public void Update(string name, Uri? image, int? parentId)
    {
        Apply(name, image, parentId);
        Version++;
    }

    private void Apply(string name, Uri? image, int? parentId)
    {
        var validName = Rules.Name(name);
        var validImage = Rules.Image(image);
        var validParentId = Rules.ReferenceId(parentId, "Parent category");

        if (Id != 0 && validParentId == Id)
        {
            throw new ValidationFailedException("A category cannot be its own parent.");
        }

        Name = validName;
        Image = validImage;
        ParentId = validParentId;
    }
}
