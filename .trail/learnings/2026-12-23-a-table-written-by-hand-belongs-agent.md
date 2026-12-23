---
title: "A table written by hand belongs in the Atlas desired state, not only in a migration"
author: Agent
date: 2026-12-23
branch: docs/101-schema-recipes
cost: { minutes: 6, tokens: 142954 }
id: l-8feb78bd
scope: repo
status: active
replaces: l-8424df0d
src: agent
touches:
  - docs/guide/migrations.md
---

## Decided
The Atlas recipe uses a folder of SQL files as the desired state: the generated script first, then what a person adds by hand, whole tables included. A shared table's required column that one entity leaves out is fixed with a column default. Each recipe was run once, by hand, from the text of the guide's code blocks. Nothing reruns them: after editing one, run it again.

## Tried and ruled out
A hand-written table only in a migration: Atlas 1.4.8 drafts a DROP TABLE for it. Dropping the NOT NULL to stop the failing insert: schema validation then reports the column. Writing hand additions into the generated script: the snapshot test overwrites it.

## Watch out
Atlas writes a renamed column as a drop and an add, and refuses an edited migration folder until it is hashed again. DbUp treats a tagged dollar quote as a variable and refuses the script. A mapping that names a schema, public included, makes the script need CREATE on the database, even when the schema exists.

In the code: docs/guide/migrations.md, "What to add by hand" and "Using a migration tool"; desired/2_by_hand.sql in the Atlas recipe.
