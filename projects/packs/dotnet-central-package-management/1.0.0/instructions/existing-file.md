## Check Directory.Packages.props

Luna keeps a `Directory.Packages.props` that already existed. In that case, add
the package versions that you want from the pack's file, and add this line
before the closing `</Project>` tag, so that packs can add package versions as
files in `eng/packages/`:

```xml
<Import Project="$(MSBuildThisFileDirectory)eng/packages/*.props" Condition="Exists('$(MSBuildThisFileDirectory)eng/packages')" />
```
