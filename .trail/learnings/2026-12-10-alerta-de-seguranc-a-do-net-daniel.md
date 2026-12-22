---
title: Alerta de segurança do .NET quebra o CI AOT; atualize só o pacote que traz a dependência vulnerável
author: Daniel
date: 2026-12-10
branch: fix/dotnet-security-advisory
cost: { minutes: 23, tokens: 58768 }
id: l-415b5491
scope: repo
status: active
src: agent
touches:
  - Directory.Packages.props
  - Torpor.slnx
---

## Decided
When a new .NET security advisory flags a package (2026-12-10: System.Text.Json 11.0.0, GHSA-jhxf-6qff-p2jg, patched in 11.0.1), the Native AOT CI jobs fail at restore with NU1903 treated as an error, on every branch including main, even for PRs that change no code. Fix it by bumping the package that pulls the vulnerable one transitively (Microsoft.Extensions.* 11.0.0 -> 11.0.1, which brings System.Text.Json 11.0.1), not by suppressing the audit.

## Tried and ruled out
Bumping EF Core 10.0.15 -> 10.0.16 in the same change: Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4 still pulls EF Core Relational 10.0.15, so the benchmark projects get MSB3277 version-conflict warnings. EF Core was not in the advisory, so it stays at 10.0.15.

## Watch out
main is a protected branch: a direct push is rejected ("protected branch hook declined"), even when the owner asks to merge straight to main. Land through a PR (squash, or rebase-merge when the owner wants the commits kept).

In the code: Directory.Packages.props (Hosting group); verify with `dotnet list Torpor.slnx package --vulnerable --include-transitive`.
