## Check Directory.Build.props

Luna keeps a `Directory.Build.props` that already existed. In that case, copy
the settings that you want from the pack's file, and add this line before the
closing `</Project>` tag, so that packs can add build settings as files in
`eng/build/`:

```xml
<Import Project="$(MSBuildThisFileDirectory)eng/build/*.props" Condition="Exists('$(MSBuildThisFileDirectory)eng/build')" />
```
