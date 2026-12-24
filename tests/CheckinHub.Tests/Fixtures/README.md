# Offline data-availability fixtures

These files are **third-party/publicly documented response shapes**, not responses from a CheckinHub user account. No cookies, tokens, UIDs, or real names are included. Tests never send authenticated requests.

- Genshin: `UIGF-org/mihoyo-api-collect` commit `be9e975a797110fffa80bdfa989d812f08274f5a`, `hoyolab/user/game_account_info.md` (#genshin-dailynote), plus HoYoAPI `IGenshinDailyNote` docs. The fixture trims the account data to resin/commission/expedition/home fields and replaces avatar URLs with clearly invalid example hosts. The two shown remained_time values (50850 and 1954) are from the published sample. Mixed Finished/Ongoing/unknown variants are constructed during tests.
- Star Rail nonempty: `HoYoAPI IHSRNote` / `IHSRExpedition` docs (name, avatars[], remaining_time, status). Values are illustrative schema-shaped data for deterministic offline checks, not a verbatim capture. Counts-only file follows StarRailUID PR #61’s reported `expeditions:[]` shape.
- ZZZ: the same fixed UIGF commit, #zzz-dailynote sample. Trimmed to relevant fields; root bounty_commission/survey_points/member_card are preserved. Tests mutate copies for null, unknown, missing and boundary cases.
- Wuwa: `TomyJan/Kuro-API-Collection` `API/gamer/widget/game3/getData.md` sample subset. The timestamp is deliberately historical; fresh/stale/missing timestamps are derived in tests by replacing this one field.
- Arknights: field names and state==2 semantics from `nemowang2003/skland-api` recruit/hire modules and their schema models; timestamps are placeholders overwritten with offsets from the test clock. Each test labels its derived boundary data.
- Endfield: WarEchoes schema from `nonebot-plugin-skland` (and akeF models): seasons/weeks/stars/allPlusTasks/dungeonGroups. Static currentTs makes the active/old/future interval choice deterministic. Images are normalized placeholders. Derived rating S+/A… was a plugin heuristic, not returned by this fixture.

These fixtures prove our parsers handle documented structures offline. They do not prove that every account receives every optional field, nor that a live endpoint is currently reachable. The implementation note records those limits.
