# Three ways to use project memory

[First run](GETTING-STARTED.md) · [Tools](MCP-INTEGRATION.md) · [Privacy](PRIVACY.md)

## A decision changes between sessions

An assistant records the passenger boarding pier. A second assistant later receives a corrected notice. It saves the new decision and uses `supersede_note` with the old and replacement IDs. The first assistant can then verify its earlier quote, see that it is no longer current and retrieve the new note.

Try this in the [harbor example](../README.md#try-the-demo). Reduce the budget to 256 bytes. Inspect which neighboring lines disappear, then open the full source.

## A long technical runbook

Import one procedure per note. Give each a descriptive heading and keep a rule and its critical exceptions on the same line. Search by an identifier with `recall_evidence`, then expand the original when `partial` is true. Use hybrid mode if paraphrases matter and the project permits model calls.

Build a small set of real queries and expected note IDs. Measure [ranking quality](EVALS.md) and [the final visible excerpt](EVIDENCE.md) separately. A high recall score cannot show whether a truncated answer lost a condition.

## A team shares procedures

Store durable procedures with `save_skill` and version each publication. Team members can use `search_skills` and `get_skill` from different clients. Set a publication mode for each user in the project. Review synthesized changes in the browser and undo the latest publication if necessary.

Use [a dry run](SKILLS.md#sync-published-files) to see which local files would change before syncing. The local copies remain independent until the next sync.
