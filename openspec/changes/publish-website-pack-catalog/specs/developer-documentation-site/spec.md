# Developer documentation site changes

## ADDED Requirements

### Requirement: Publish a static public pack catalog

The site SHALL generate a searchable detail page for the latest non-draft
release of each public pack. Its pre-rendered catalog SHALL list directly
installable packs and offer client-side text, type, and tag filters. The tag
filter SHALL offer the ten most-used tags among listed packs in descending
order of use. Detail pages
SHALL link public dependencies, their consumers, and existing pack references.

#### Scenario: Discover a pack without JavaScript

- **WHEN** a reader opens the catalog without JavaScript
- **THEN** the complete directly installable list and its detail links are
  available in the pre-rendered HTML

#### Scenario: Inspect a dependency-only pack

- **WHEN** a reader follows a dependency from a pack detail page
- **THEN** the dependency-only pack has a detail page without an install command

#### Scenario: Preview a generated installation

- **WHEN** a reader copies an install example for a directly installable pack
- **THEN** it pins the shown version and supplies only required parameters for
  the default selection, excluding fixed parameters
