namespace Example.Library;

/// <summary>Calculates page counts for a collection.</summary>
public static class Pagination
{
    /// <summary>Returns the number of pages, including a partial last page.</summary>
    /// <param name="itemCount">The number of items in the collection.</param>
    /// <param name="pageSize">The maximum number of items on a page.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The item count is negative or the page size is less than one.
    /// </exception>
    public static int CountPages(int itemCount, int pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(itemCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);

        return itemCount == 0 ? 0 : 1 + ((itemCount - 1) / pageSize);
    }
}
