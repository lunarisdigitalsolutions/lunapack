namespace Example.Library.UnitTests;

public class PaginationTests
{
    [Test]
    [Arguments(0, 25, 0)]
    [Arguments(50, 25, 2)]
    [Arguments(51, 25, 3)]
    [Arguments(int.MaxValue, 2, 1073741824)]
    public async Task CountPages_ValidInput_CountsPartialPages(int items, int size, int expected)
    {
        var pages = Pagination.CountPages(items, size);

        await Assert.That(pages).IsEqualTo(expected);
    }

    [Test]
    [Arguments(-1, 25)]
    [Arguments(1, 0)]
    [Arguments(0, -1)]
    public async Task CountPages_InvalidInput_Throws(int items, int size) =>
        await Assert
            .That(() => Pagination.CountPages(items, size))
            .Throws<ArgumentOutOfRangeException>();
}
