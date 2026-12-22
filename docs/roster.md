# Duty roster

What a person does on a date is decided in this order:

1. **The roster for that date** (`RosterDays`): a shift, a day off, or on call, optionally at a duty post.
2. **The standing shift** (`ShiftAssignments`): from a date, open-ended or until a date. Temporary cover splits the standing shift around it, so the normal shift comes back afterwards.
3. **The default shift** (code `GENERAL`, or the oldest active shift), with the days off of the shift or the work calendar.

Attendance uses the same order every time a day is calculated. Publishing a late change therefore corrects days already recorded, unless payroll has locked them.

## Planning

| Step | Where |
|---|---|
| Add an industry's shifts and rotation, or build a rotation | Attendance → Roster setup → Rotations |
| Duty posts and minimum staffing | Attendance → Roster setup |
| Set days, apply a rotation, copy, import and export | Attendance → Roster |
| Publish or discard drafts | Attendance → Roster |
| Rules (rest, weekly hours, days in a row, leave, staffing), swaps, drafts | Settings → Roster planning (`attendance.roster`), per company, country, branch or department |

Each rule is `Ignore`, `Warn` or `Block`. Going past a blocked rule needs `Attendance.Roster.Override` and a reason, which is kept with the roster and in the audit log. Employees see only what is published, under My roster, and ask for swaps there.

In a rotation, *days between employees* moves each next person further into the cycle: 4 on a 4-on 4-off rotation gives two crews that relieve each other.

## Overtime and allowances

- Overtime comes from the shift's own overtime rule, else the company's, else the rule without a company.
- Overtime inside the night window (`attendance.general`: `nightStart`, `nightEnd`) is paid at the night rate when that is higher than the day's rate.
- Overtime above the rule's monthly limit is not paid, and the payslip carries a warning.
- A shift's *allowance per day* is paid for each day worked, through the pay component `SHIFT_ALLOW`.
- New formula variables: `OT_HOURS_NIGHT`, `OT_NIGHT_EXTRA`, `SHIFT_ALLOWANCE`, `NIGHT_SHIFTS`. The standard overtime formula of existing tenants is upgraded once; a formula a tenant changed is left alone and needs `+ OT_NIGHT_EXTRA` to pay the night rate.
