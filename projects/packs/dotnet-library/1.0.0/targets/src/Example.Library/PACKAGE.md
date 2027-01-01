# Example.Library

Count how many pages a collection needs, including a partial final page:

```csharp
using Example.Library;

int pages = Pagination.CountPages(itemCount: 51, pageSize: 25); // 3
```

An empty collection needs zero pages. The item count must be nonnegative and
the page size must be positive.
