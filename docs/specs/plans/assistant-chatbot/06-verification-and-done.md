# 06 — Verification & Definition of Done

## 1. Verify theo phase

### BE (mỗi phase B1–B7)

```bash
cd ~/fpt/CAPSTONE_BE
export DOTNET_ROOT=$HOME/.dotnet
dotnet build Capstone.sln 2>&1 | grep -E "error|Build succeeded" | sort -u
dotnet test tests/APCS.Application.UnitTests/APCS.Application.UnitTests.csproj 2>&1 | grep -E "Passed!|Failed!"
dotnet test Capstone.sln 2>&1 | grep -E "Passed!|Failed!"
git diff --stat
```

Pass khi:
- Build 0 error, không có warning **mới** trong file mình sửa (so với baseline 19 warning).
- Mọi test project `Failed: 0`. Số test Application/Api/Infrastructure **tăng** so với baseline (1149 / 177 / 386).
- `git diff` không chạm file ngoài scope (đặc biệt `Generated/` ngoài 3 entity mới + `User.cs` + `AppDbContext.cs`).

Coverage (B7): không có `pwsh` nên không chạy được `Test-WithCoverage.ps1`. Chạy tương đương:

```bash
rm -rf artifacts/coverage/raw
dotnet test tests/APCS.Application.UnitTests/APCS.Application.UnitTests.csproj -- \
  --results-directory "$PWD/artifacts/coverage/raw" --coverage --coverage-output-format cobertura
dotnet tool restore
dotnet tool run reportgenerator "-reports:artifacts/coverage/raw/*.cobertura.xml" "-targetdir:artifacts/coverage/assistant" \
  "-reporttypes:TextSummary" "-classfilters:+APCS.Application.Features.Assistant.*"
head -15 artifacts/coverage/assistant/Summary.txt
```

Lệnh này đã được chạy thử trên Linux (Microsoft Testing Platform `--coverage`, giống `Test-WithCoverage.ps1`).

Mục tiêu: `APCS.Application.Features.Assistant.*` ≥ 80% line, ≥ 70% branch. Thiếu thì bổ sung test, không hạ ngưỡng. `artifacts/` không được commit.

### FE (mỗi phase F1–F6)

```bash
cd ~/fpt/CAPSTONE_FE
PNPM=/home/nhat/.nvm/versions/node/v22.20.0/bin/pnpm
CHANGED=$(git diff --name-only --diff-filter=ACMR HEAD -- 'src/**/*.ts' 'src/**/*.tsx'; git ls-files --others --exclude-standard -- 'src/**/*.ts' 'src/**/*.tsx')
$PNPM exec eslint $CHANGED --fix --max-warnings=0
$PNPM exec tsc --noEmit
$PNPM test
```

Cuối F6 thêm:

```bash
$PNPM build
```

Pass khi: eslint 0 warning trên file đã sửa, `tsc` sạch, toàn bộ vitest pass (số test tăng so với baseline F0), `pnpm build` thành công.

## 2. Definition of Done

### Chức năng
- [ ] FAQ: câu hỏi trong `faq-seed.md` được trả lời đúng, có Sources; câu ngoài FAQ thì nói không biết (S1, S2).
- [ ] Tool query trả dữ liệu thật của user đang đăng nhập, không lộ dữ liệu user khác (S3, S4, test owner).
- [ ] Canvas patch: Apply → undo 1 bước → Save chạy đúng (S5).
- [ ] Choice chips, starter chips, confirm chips, apply chips, navigate chip, retry chip đều hoạt động (S6, S7, S13, S17).
- [ ] Lệnh ghi chỉ chạy sau Confirm; expired/double-click được chặn (S7–S11).
- [ ] Admin chỉ có FAQ + navigate + choices (S12).
- [ ] Rate limit, stop, lịch sử hội thoại hoạt động (S14–S16).
- [ ] Bot có mặt ở mọi trang seller + admin, không đè UI canvas (S18, S19).

### Kiến trúc & code
- [ ] `Application` không reference `Google.GenAI`/`Microsoft.Extensions.AI` (`grep -rn "Google.GenAI\|Microsoft.Extensions.AI" Application/` rỗng).
- [ ] Không controller nào inject Infrastructure; không service nào inject `AppDbContext`.
- [ ] Không file `Generated/` nào bị sửa tay.
- [ ] Không comment thừa trong code mới (`git diff | grep -E "^\+.*(//|/\*)"` chỉ còn directive bắt buộc hoặc URL).
- [ ] FE: không gọi `useQuery`/`useMutation` từ `@tanstack/react-query` trong component; không `fetch(` tới backend; không `console.log`; mọi UI từ shadcn primitives.
- [ ] Store `assistant.ts` không import gì từ `@/api`.
- [ ] Không secret trong diff (`git diff | grep -i -E "apikey|password|secret"` chỉ ra tên field/config, không ra giá trị).

### Test
- [ ] Mọi test case ở `05-testing.md` § 1, § 2 đã viết và pass (hoặc ghi rõ lý do deferred).
- [ ] Coverage Assistant ≥ 80% line / 70% branch.
- [ ] Kịch bản S1–S20 đã chạy, có bảng kết quả.

### Docs
- [ ] `CAPSTONE_BE/docs/ASSISTANT.md` + dòng trong `AGENTS.md`.
- [ ] `scripts/sql/assistant-chatbot.sql` có trong repo (để user apply lên Neon sau).
- [ ] FE rules đã commit (F0).

## 3. Báo cáo cuối gửi user

```
## Kết quả
- BE: <số commit>, test: Application X (+n), Api Y (+n), Infrastructure Z (+n), coverage Assistant L%/B%
- FE: <số commit>, vitest N (+n), build OK
- Kịch bản S1–S20: bảng pass/fail
## Lệch plan
- ...
## Việc cần user làm
- Apply scripts/sql/assistant-chatbot.sql lên Neon (khi user yêu cầu)
- Ingest FAQ trên môi trường thật
- Duyệt và cho phép push + tạo PR
```

## 4. PR (chỉ khi user yêu cầu)

BE:

```bash
cd ~/fpt/CAPSTONE_BE
git fetch origin && git rebase origin/merge-version-sc3
dotnet test Capstone.sln
git push -u origin feat/assistant-chatbot
gh pr create --base merge-version-sc3 --head feat/assistant-chatbot --title "feat: add assistant chatbot with faq rag and workflow tools" --body-file /tmp/pr-be.md
```

FE:

```bash
cd ~/fpt/CAPSTONE_FE
git fetch origin && git rebase origin/merge-version-mc3
$PNPM test && $PNPM build
git push -u origin feat/workflow-chatbot
gh pr create --base merge-version-mc3 --head feat/workflow-chatbot --title "feat: add app-wide assistant chat with chips" --body-file /tmp/pr-fe.md
```

Body PR: điền theo `.github/pull_request_template.md` của từng repo (nếu có). Bao gồm: mục đích, design pattern chính, endpoint/SSE contract, cách test, schema SQL cần apply lên Neon, việc deferred. **Không** thêm dòng "🤖 Generated with ...", không comment follow-up lên PR.
