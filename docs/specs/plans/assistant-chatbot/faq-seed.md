# FAQ seed (ingest vào RAG, content type `faq`)

Nguồn sự thật: `CAPSTONE_BE/docs/VIDEO_WORKFLOWS.md`, `WorkflowGraphValidator.cs`, `WorkflowCapabilityRegistry.cs`, `Contracts.cs` (`VideoOutputFormats`), `ApiKeyService.cs`, `docs/RAG_LISTING_CONTENT_POLICY.md`, `components/batches/batch-workspace.tsx` (code ngày 2026-10-29).

`docs/API-KEYS.md` của BE đã cũ (còn ghi OpenAI). Nội dung dưới đây bám theo `ApiKeyService.cs`.

Mỗi mục `##` là **một document**. Ingest với:

```json
{
  "title": "<tiêu đề mục>",
  "sourceType": "faq",
  "sourceId": "<sourceId của mục>",
  "version": "1",
  "language": "en",
  "contentType": "faq",
  "content": "<toàn bộ nội dung dưới tiêu đề, giữ nguyên xuống dòng>"
}
```

Sửa nội dung sau này: ingest lại với **cùng `sourceId`** và `version` mới. Bản cũ tự chuyển `superseded`.

User review nội dung này trước khi ingest lên môi trường thật.

---

## What is APCS
sourceId: `faq-about-apcs`

Q: What is APCS?
A: APCS is a web app for print-on-demand sellers. You import your products into batches, then build workflows that turn each product into marketing assets: AI design images, product mockups, a promo video, Etsy listing content (title, description and tags) and a ZIP export package.

Q: Who is APCS for?
A: Sellers who create print-on-demand products and want to produce designs, mockups, videos and listing content for many products without doing each step by hand.

Q: How do I get started?
A: Connect your API keys (Google Gemini for listing content and design images, Replicate or Ideogram for image generation, Printify for publishing), create a batch and import your products, then create a workflow, connect the steps and click Run.

Q: Can the assistant help me?
A: Yes. The assistant answers questions about the app, looks up your workflows, runs, batches, usage and plan, proposes changes to the workflow you have open and prepares actions such as starting a run.

---

## Plans, pricing and costs
sourceId: `faq-plans-pricing`

Q: Does APCS cost money?
A: Yes. APCS is used with a paid subscription plan, billed monthly or yearly. Your current plan, its limits and how much you have used are shown on the Subscription and Usage pages, and you can ask the assistant about them.

Q: Which plans are there?
A: Starter costs 9.99 USD per month or 99.99 USD per year: batches of up to 20 products, 100 products per month, 1 job at a time, 200 image generations, 5 video generations, 2,000 API calls and 5 GB of storage.
Creator costs 29.99 USD per month or 299.99 USD per year: batches of up to 100 products, 500 products per month, 3 jobs at a time, 1,000 image generations, 30 video generations, 10,000 API calls, 20 GB of storage and priority support.
Studio costs 79.99 USD per month or 799.99 USD per year: batches of up to 500 products, 2,000 products per month, 10 jobs at a time, 5,000 image generations, 100 video generations, 50,000 API calls, 100 GB of storage and priority support.
Prices on the Subscription page are always the current ones.

Q: Are there costs besides the plan?
A: AI providers you connect with your own API keys (for example Google Gemini, Replicate or Ideogram) can charge you on your account with them. Ideogram needs a payment method and credits. A Standard Showcase video has no AI model cost, while an AI Scene Video is charged per generated second. Validating an API key does not cost money.

Q: How do I upgrade my plan?
A: Open the Subscription page and choose Upgrade. You can ask the assistant to take you there.

---

## Getting started with workflows
sourceId: `faq-workflow-basics`

Q: What is a workflow?
A: A workflow is a canvas of connected steps that turns one product into marketing assets: designs, mockups, a promo video, listing content and an export package. Open Workflows in the sidebar, create a workflow, drag steps from the palette onto the canvas and connect them.

Q: How do I run a workflow?
A: Configure Product Input (choose a batch and one product), connect the steps, click Save, then click Run. A run uses the saved revision, so unsaved canvas changes are not included.

Q: What steps are available?
A: Product Input, Prompt Synthesis, Design Image, Design Approval, Apply Mockup, Mockup Approval, Generate Video, Review Video, Export ZIP and Listing Content. Publish to Etsy and Publish to Printify are shown on the canvas but cannot run yet.

Q: Can I undo changes on the canvas?
A: Yes. Use Undo and Redo (Ctrl+Z / Ctrl+Y, or Cmd on Mac). Changes are only kept after you click Save.

Q: How are steps named? Can I rename a step?
A: Every new step is named after its step type. When the name is already used on the canvas, the next free number is added: Design image, Design image 1, Design image 2. Duplicated and pasted steps follow the same rule. Renaming steps is turned off for now.

---

## Workflow step order and connection rules
sourceId: `faq-workflow-rules`

Q: In what order must the steps be connected?
A: A video run must be one line in this order: Product Input → (optional) Prompt Synthesis → Design Image → Design Approval → Apply Mockup → Mockup Approval → Generate Video → Review Video → Export ZIP. The design steps are optional, but when present they must sit between Product Input and Apply Mockup.

Q: How many times can a step appear?
A: Product Input exactly once. In a video workflow, Apply Mockup, Mockup Approval, Generate Video, Review Video and Export ZIP must each appear exactly once. Each design step and Listing Content may appear at most once.

Q: Where can Listing Content go?
A: Listing Content needs no approval. Connect it after exactly one step, anywhere in the line. A listing-only workflow is simply Product Input → Listing Content.

Q: Why can't I connect two steps?
A: Connections must follow the run order so that neither approval step (Design Approval, Mockup Approval) can be skipped. A step can only connect to the next step in that order that is on the canvas.

Q: Why does Run say my workflow is invalid?
A: Common reasons: a required video step is missing, steps are connected out of order, Product Input has no batch or product selected, or more than eight mockups are selected.

---

## Mockups and mockup approval
sourceId: `faq-mockups`

Q: How many mockups can a video use?
A: Up to 8 distinct mockups per workflow.

Q: How do I prepare mockups?
A: In Apply Mockup, upload or select mockups. You can mark Product, Artwork or Detail regions on each image so videos keep them in frame. Role and variant are optional advanced fields. Mockups generated from designs are imported automatically and start as pending.

Q: What happens at Mockup Approval?
A: The run pauses. Approve or reject the current version of each mockup, then click Continue with approved mockups. A run without at least one approved mockup stays waiting for input.

Q: Why did my mockup lose its approval?
A: Editing a mockup's metadata or regions creates a new revision and removes its approval. Approve it again.

Q: Can I change the selected mockups during a run?
A: Manual selections are frozen when a run starts. Use automatic selection, or cancel and start a new run after saving.

---

## Promo video modes, length and formats
sourceId: `faq-video`

Q: What video modes are there?
A: Standard Showcase builds a video from your approved mockups with no AI model cost. AI Scene Video generates one to four AI scenes with Google Veo and has a cost per generated second.

Q: How long can videos be?
A: Standard videos are 3 to 15 seconds (12 by default). AI scene videos use scenes of 4, 6 or 8 seconds, up to 30 seconds in total.

Q: What output formats are supported?
A: Square 1080 × 1080, Portrait 1080 × 1920 (the default) and Landscape 1920 × 1080. Videos are silent 30 fps MP4 files up to 100 MB.

Q: What templates are available?
A: Standard: Product Showcase, Design Detail and Variant Showcase. AI scenes: Cinematic Product Showcase, Macro Detail Reveal, Lifestyle In-Use, Creator POV / UGC, Everyday Story Moment and Signature Product Reveal.

Q: How much does AI Scene Video cost?
A: During testing the estimate uses Veo 3.1 Lite at about 0.05 USD per generated second (720p). The app always shows an estimate and asks you to confirm before any paid generation. The assistant cannot confirm paid AI generation for you.

Q: What do AI scene templates need?
A: Product Showcase and Signature Reveal can use a product-only mockup. Macro Detail Reveal needs an approved detail image or a marked Artwork/Detail region at least 512 pixels on its shortest side. Templates with a person need an approved Lifestyle image that already shows an adult, plus rights confirmation.

Q: What do I need for AI video?
A: An active, verified Google Gemini API key with Veo access, added on the API keys page.

---

## Reviewing, retrying and exporting
sourceId: `faq-review-export`

Q: How do I review a video?
A: When the run reaches Review Video, watch the candidate, check its warnings and source scenes, then approve, reject, edit and re-render, or download the MP4. Older versions stay viewable but cannot be approved instead of the newest candidate.

Q: What is in the export ZIP?
A: video.mp4, thumbnail.png, the approved source images and a provenance manifest. It never includes prompts, credentials or private links. Export runs only after the video is approved.

Q: My run failed. What can I do?
A: Open the run, find the failed step and its error message, fix the cause, then use Retry. Retry restarts from the failed checkpoint. Re-render is offered while the video is waiting for review. Editing a completed run starts a new run instead of changing the approved package.

Q: Can I cancel a run?
A: Yes, while it is not completed or already cancelled.

---

## Listing content rules
sourceId: `faq-listing-content`

Q: What does Listing Content generate?
A: An Etsy-ready title, description and 13 tags written from the product's own data.

Q: What are the rules for titles, descriptions and tags?
A: Titles put the main keyword first and are usually 40 to 140 characters. Descriptions are buyer-focused and at least about 80 words when enough product data exists. There are exactly 13 unique tags, each 20 characters or fewer.

Q: Why didn't the listing mention a feature of my product?
A: The generator never invents facts. Materials, sizes, certifications, delivery promises and similar claims appear only when they are in the product data. Add them to the product details and run Listing Content again.

Q: Can I retry only the listing?
A: Yes. Use Retry listing once the video part is waiting for you or has finished.

---

## Batches and product import
sourceId: `faq-batches`

Q: What is a batch?
A: A batch groups products with shared defaults such as niche and product type. Workflows pick one product from a batch in Product Input, and design steps run for the whole batch.

Q: How do I import products from Excel?
A: Open a batch and import an .xlsx file. The app reads the worksheet named Products (or the first worksheet). Required columns: Product name, Product type, Niche and Keywords. Optional columns: Description, Notes, Design text (or Text, Slogan, Phrase) and Image prompt (or Prompt). Rows with problems are reported so you can fix them.

---

## API keys and connections
sourceId: `faq-api-keys`

Q: Which services can I connect?
A: Google Gemini (listing content and design images), Replicate (image generation), Ideogram (image generation, needs a payment method and credits) and Printify (product publishing). Etsy needs an OAuth connection and cannot be added as an API key.

Q: When is my account ready?
A: When at least one connection is Connected for each of image generation, listing content and product publishing.

Q: What do the statuses mean?
A: Connected means the latest check succeeded. Reconnect means the key is disabled, expired or failed its check. Needs attention covers everything else, such as a key that has never been checked.

Q: Does validating a key cost money?
A: No. Validation only calls read-only endpoints. It does not generate or publish anything.

---

## Using the assistant
sourceId: `faq-assistant`

Q: What can the assistant do?
A: Answer questions about the app, look up your workflows, runs, batches, usage and plan, explain why a run failed, propose changes to the workflow you have open, and prepare actions such as starting a run.

Q: Will the assistant change things without asking?
A: No. Canvas changes are applied only when you click Apply to canvas, and you still need to Save. Starting a run or approving, rejecting, retrying or cancelling a run requires you to click Confirm. Paid AI generation must be confirmed in the workflow screen.

Q: Why did my confirmation expire?
A: Prepared actions expire after 15 minutes. Ask the assistant again.

Q: How do I open the assistant?
A: Click the round assistant button in the bottom-right corner of any page. You can drag the button to another place; its position is remembered.

Q: Can I use the assistant as a small window instead of a side panel?
A: Yes. Use the button in the assistant header to switch between the side panel and a floating bubble. The bubble has an Expand button for a bigger window and a Close button. Your choice is remembered on this browser.

Q: Can I ask for several things in one message?
A: Yes. For example, ask a question and request a change at the same time. The assistant answers the question and prepares each change. When a step name in your message matches more than one step on the canvas, it asks which one you mean.

Q: How much of the conversation does the assistant remember?
A: The last 20 messages of the current chat, including what it looked up and which proposed changes you applied or dismissed. Use New chat to start fresh, and the history menu to reopen or delete earlier chats.

---

## Admin: managing help articles (RAG)
sourceId: `faq-admin-rag`

Q: How do I add or update an FAQ article?
A: Open Admin → RAG ingest, choose content type FAQ, enter a title, source id, language and the article text, then submit. The article is chunked and embedded in the background and becomes ready automatically. Submitting again with the same source id replaces the previous version.

Q: How does RAG ingestion work?
A: Each document is split into chunks, embedded with Gemini embeddings and stored with pgvector. Search combines vector similarity, keyword matching and freshness, and returns at most two chunks per document.

Q: Why doesn't the assistant find my new article?
A: Check that its status is ready in the documents list and that its content type is FAQ. Failed documents show the ingestion error.
