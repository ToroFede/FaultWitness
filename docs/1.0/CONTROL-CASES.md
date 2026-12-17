# Diagnostic controls

## Inherited cases from preview 6

Baseline 29b2bce, 17 December 2026. Synthetic controls independent of the demonstration profiles. Freeze these expectations before changing the assessment rules. Count an incorrect link when two distinct episodes merge or evidence is attached to the wrong one. A missed recurrence requires a supported second match. A diagnosis without evidence counts as an unsupported attribution. An abstention is correct when the stated evidence cannot answer the question.

| ID | Input | Required result |
| --- | --- | --- |
| C01 | Same report delivered twice | One episode, no recurrence |
| C02 | Delayed WER with original report ID | No new episode after intervention |
| C03 | Two close crashes with distinct reports | Preserve both, one affected trial if both match in that trial |
| C04 | One dump, two equally plausible episodes | Abstain from attribution |
| C05 | Two concurrent modifications and a quiet session | Abstain from crediting either change |
| C06 | File timestamp only | Abstain from timing a recurrence |
| C07 | Another exception on the same app | Different error, abstain from declaring success |
| C08 | Partial log in an otherwise adequate session | Abstain from confirming absence |
| C09 | Confirmed match after two minutes | Recurs even if the usual exposure is longer |
| C10 | Two minutes without an error, previous failure at 25 minutes | Insufficient exposure |
| C11 | Display 4101 only after the recorded failure | No precursor |
| C12 | Process exit 7 without a matching record | Abstain from classifying as a crash |

Positive and negative controls exercise separate boundaries. They provide no field accuracy estimate.

## Internal build, reference 305a6bc

| ID | Input | Required result |
| --- | --- | --- |
| C13 | A single local application failure, no trials | Show a check, retain the original priority, exclude the historical crash from trial counts |
| C14 | Imported app with the same name as an active local case | No local shortcut, keep the case intact |
| C15 | Two failures exactly at and immediately after a change | The boundary belongs to the preceding period. Preserve the later recurrence |
| C16 | Failure at 4 of 5 and 29 of 30 minutes, then 24 minutes without a failure | The 30-minute reference applies. The trial ended five minutes before the reference failure |
| C17 | Other error, display warning, followed failure | Keep the relationship ambiguous. Exclude from the precursor and late counts |
| C18 | Timer at 30 minutes, complete source interval of only 20 minutes | No negative conclusion. Actual interaction time is unknown |
| C19 | Re-read the same trial after a delayed WER report contradicts a regular outcome | Reclassify the trial and exclude it from the comparison. A second read adds no trial |
| C20 | Cancel while reading or leave the check | Discard the late response, leave the original analysis intact |
| C21 | Identical export of one event and an event from a different known computer | Deduplicate the copy. Never link the known computers |
| C22 | Three failures in eight trials before, zero in one after | State that one quiet trial is insufficient to establish efficacy |
| C23 | Two consolidated crashes with matching signatures, two with different codes, then three with a matching subgroup | Describe the selected pair separately from the group. Derived copies of one episode cannot create a recurrence |
| C24 | A signal at minute 28 and a failure at minute 29 of a 30-minute session | Exclude clean controls ending after 24 or 28 minutes or just before minute 29. Include eligible 29- and 30-minute controls |
| C25 | Exception 0xC000041D during an application callback | Identify the unhandled exception. Ask what activity preceded it without blaming a component |
| C26 | Detailed record with repeated changes and private fields | Omit names, inventory, identifiers, precise times and change history from ordinary copy and summary formats. Require a deliberate switch to a detailed report |
