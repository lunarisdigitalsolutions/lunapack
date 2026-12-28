const { readFile } = require('node:fs/promises')
const path = require('node:path')

module.exports = function packCatalog(context) {
  return {
    name: 'lunapack-catalog',
    async loadContent() {
      return JSON.parse(
        await readFile(
          path.join(context.siteDir, '.generated/pack-catalog.json'),
          'utf8'
        )
      )
    },
    async contentLoaded({ content, actions: { addRoute, createData } }) {
      const list = content
        .filter((pack) => pack.directInstallable)
        .map(({ id, description, type, tags, whenToUse }) => ({
          id,
          description,
          type,
          tags,
          whenToUse
        }))
      const tagCounts = new Map()
      for (const { tags } of list) {
        for (const tag of new Set(tags)) {
          tagCounts.set(tag, (tagCounts.get(tag) ?? 0) + 1)
        }
      }
      const popularTags = [...tagCounts]
        .sort(
          ([left, leftCount], [right, rightCount]) =>
            rightCount - leftCount || left.localeCompare(right, 'en')
        )
        .slice(0, 10)
      addRoute({
        path: '/packs',
        exact: true,
        component: '@site/packs/Catalog',
        modules: {
          catalog: await createData(
            'installable.json',
            JSON.stringify({ packs: list, popularTags })
          )
        }
      })

      for (const pack of content) {
        addRoute({
          path: `/packs/${pack.id}`,
          exact: true,
          component: '@site/packs/PackDetail',
          modules: {
            pack: await createData(`${pack.id}.json`, JSON.stringify(pack))
          }
        })
      }
    }
  }
}
