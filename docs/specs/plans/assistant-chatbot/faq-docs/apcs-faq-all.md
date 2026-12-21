# APCS Help Center FAQ

## What is APCS

Q: What is APCS?
A: APCS is a web app for print-on-demand sellers. You import your products into batches, then build workflows that turn each product into marketing assets: AI design images, product mockups, a promo video, Etsy listing content (title, description and tags) and a ZIP export package.

Q: Who is APCS for?
A: Anyone who wants to sell print-on-demand products, whether you are just starting or already run a shop. APCS speeds up the work of getting from a product idea to designs, mockups, a promo video and a ready listing.

Q: How does APCS save me time?
A: Instead of making designs, mockups, videos and listing text one by one, you import your products once and run a workflow that produces them for you. You only review and approve the results at the approval steps.

Q: Does APCS sell my products?
A: No. APCS creates the marketing assets and listing content for your products. It does not sell products or handle orders. You sell through your own shop, such as Etsy with Printify.

Q: How do I get started?
A: Add your API keys on the API keys page (Google Gemini is enough for listing content, design images and AI videos; Ideogram is an optional alternative for design images), create a batch and import your products, then create a workflow, connect the steps and click Run.

Q: Can the assistant help me?
A: Yes. The assistant answers questions about the app, looks up your workflows, runs, batches, usage and plan, proposes changes to the workflow you have open and prepares actions such as starting a run.

Q: How is APCS different from using AI tools and design apps separately?
A: APCS puts the whole path in one place. You import many products once, and APCS creates designs, mockups, a promo video and listing content for each product, keeps them connected to that product, and pauses at approval steps so you decide what moves forward.

Q: What does APCS create for each product?
A: AI design images, product mockups, a promo video, an Etsy-ready listing (title, description and 13 tags) and a ZIP export package with the approved video and images.

Q: What do I need before I start?
A: An APCS account, at least one API key (a Google Gemini key is enough for listing content, design images and AI videos; an Ideogram key is an optional alternative for design images) and your products, either added by hand or imported from an Excel .xlsx file. You do not need an Etsy or Printify connection to create designs, mockups, videos and listings.

Q: Which product types does APCS support?
A: T-shirt, hoodie, mug, poster, tote bag and phone case.

Q: Do I still review the results myself?
A: Yes. Designs, mockups and videos pause at approval steps, and nothing moves on until you approve it. You also review the listing content before you use it.

## Plans, pricing and costs

Q: Does APCS cost money?
A: Yes. APCS is used with a paid subscription plan, billed monthly or yearly. Your current plan, its limits and how much you have used are shown on the Subscription and Usage pages, and you can ask the assistant about them.

Q: Which plans are there and how much do they cost?
A: APCS offers several subscription plans that differ in batch size, monthly product volume, simultaneous jobs, image and video generations, API calls and storage. Ask the assistant for the current plans with their prices and limits, or open the Subscription page to compare them and upgrade. The assistant can also tell you your current plan, your usage and your renewal date.

Q: Are there costs besides the plan?
A: AI providers you connect with your own API keys (for example Google Gemini, Replicate or Ideogram) can charge you on your account with them. Ideogram needs a payment method and credits. A Standard Showcase video has no AI model cost, while an AI Scene Video is charged per generated second. Checking an API key only reads basic information from the provider and does not generate anything.

Q: How do I upgrade my plan?
A: Open the Subscription page and choose Upgrade. You can ask the assistant to take you there.

Q: Can I downgrade my plan?
A: Yes. Open the Subscription page and choose a lower plan. The change takes effect at the start of the next billing cycle, and your current plan's limits stay in force until then. You can cancel a scheduled downgrade before it takes effect.

Q: Can I cancel my subscription or get a refund?
A: No. APCS does not support cancelling a subscription or refunds. If you no longer need your current plan, you can downgrade to a lower plan.

Q: What does it cost to create content for one product?
A: Your subscription plan covers using APCS and sets your limits. On top of that, AI providers you connect with your own API keys charge you on your account with them for the designs, listing content and AI videos they generate. A Standard Showcase video has no AI model cost. An AI Scene Video is charged per generated second, and the app shows an estimate and asks you to confirm first.

## Getting started with workflows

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

## Workflow step order and connection rules

Q: In what order must the steps be connected?
A: Today a video run is a single line in this order: Product Input → (optional) Prompt Synthesis → Design Image → Design Approval → Apply Mockup → Mockup Approval → Generate Video → Review Video → Export ZIP. The design steps are optional, but when present they must sit between Product Input and Apply Mockup. Support for connecting steps along more than one path is planned for a future update.

Q: Why can't I connect two steps?
A: Connections must follow the run order so that neither approval step (Design Approval, Mockup Approval) can be skipped. A step can only connect to the next step in that order that is on the canvas.

Q: Why does Run say my workflow is invalid?
A: Common reasons: a required video step is missing, steps are connected out of order, Product Input has no batch or product selected, or more than eight mockups are selected.

## Mockups and mockup approval

Q: How many mockups can a video use?
A: A promo video can use up to 8 different mockups. Select them in Apply Mockup; selecting more than 8 makes the workflow invalid.

Q: How do I prepare mockups?
A: In Apply Mockup, upload or select mockups. You can mark Product, Artwork or Detail regions on each image so videos keep them in frame. Role and variant are optional advanced fields. Mockups generated from designs are imported automatically and start as pending.

Q: What happens at Mockup Approval?
A: The run pauses. Approve or reject the current version of each mockup, then click Continue with approved mockups. A run without at least one approved mockup stays waiting for input.

Q: Why did my mockup lose its approval?
A: Editing a mockup's metadata or regions creates a new revision and removes its approval. Approve it again.

Q: Can I change the selected mockups during a run?
A: Manual selections are frozen when a run starts. Use automatic selection, or cancel and start a new run after saving.

## Promo video modes, length and formats

Q: What video modes are there?
A: Standard Showcase builds a video from your approved mockups with no AI model cost. AI Scene Video generates one to four AI scenes with Google Veo and has a cost per generated second.

Q: How long can videos be?
A: Standard videos are 3 to 15 seconds (12 by default). AI scene videos use scenes of 4, 6 or 8 seconds, up to 30 seconds in total.

Q: What output formats are supported?
A: Square 1080 × 1080, Portrait 1080 × 1920 (the default) and Landscape 1920 × 1080. Videos are silent 30 fps MP4 files up to 100 MB.

Q: What templates are available?
A: Standard: Product Showcase, Design Detail and Variant Showcase. AI scenes: Cinematic Product Showcase, Macro Detail Reveal, Lifestyle In-Use, Creator POV / UGC, Everyday Story Moment and Signature Product Reveal.

Q: How much does AI Scene Video cost?
A: It is charged per generated second by Google, so the cost depends on the total length. The app always shows an estimate and asks you to confirm before any paid generation. The assistant cannot confirm paid AI generation for you.

Q: What do AI scene templates need?
A: Product Showcase and Signature Reveal can use a product-only mockup. Macro Detail Reveal needs an approved detail image or a marked Artwork/Detail region at least 512 pixels on its shortest side. Templates with a person need an approved Lifestyle image that already shows an adult, plus rights confirmation.

Q: What do I need for AI video?
A: An active, verified Google Gemini API key with Veo access, added on the API keys page.

## Reviewing, retrying and exporting

Q: How do I review a video?
A: When the run reaches Review Video, watch the candidate, check its warnings and source scenes, then approve, reject, edit and re-render, or download the MP4. Older versions stay viewable but cannot be approved instead of the newest candidate.

Q: What is in the export ZIP?
A: video.mp4, thumbnail.png, the approved source images and a manifest listing where each image came from. It never includes prompts, credentials or private links. Export runs only after the video is approved.

Q: My run failed. What can I do?
A: Open the run, find the failed step and its error message, fix the cause, then use Retry. Retry restarts from the step that failed instead of starting over. Re-render is offered while the video is waiting for review. Editing a completed run starts a new run instead of changing the approved package.

Q: Can I cancel a run?
A: Yes, while it is not completed or already cancelled.

Q: What if I don't like the result?
A: Reject it at the approval step and generate again. For a video you can edit the settings and re-render. For listing content you can click Regenerate. AI results can differ each time, so you can try again until you are happy.

## Listing content rules

Q: What does Listing Content generate?
A: An Etsy-ready title, description and 13 tags written from the product's own data.

Q: Is the listing content optimized for Etsy search?
A: Yes. Listing Content follows Etsy's own seller guidance on titles, descriptions and tags to raise the listing's SEO score, and it is written from your product's own data. Etsy's search ranking is not guaranteed, so the result is a strong starting point that you can review and edit.

Q: What are the rules for titles, descriptions and tags?
A: Titles put the main keyword first and are usually 40 to 140 characters. Descriptions are buyer-focused and at least about 80 words when enough product data exists. There are exactly 13 unique tags, each 20 characters or fewer.

Q: Why didn't the listing mention a feature of my product?
A: The generator never invents facts. Materials, sizes, certifications, delivery promises and similar claims appear only when they are in the product data. Add them to the product details and run Listing Content again.

Q: Can I retry only the listing?
A: Yes. Use Retry listing once the video part is waiting for you or has finished.

Q: Can I edit the listing text inside APCS?
A: Yes. You can review and edit the generated title, description and tags inside APCS. If you want a fresh version instead, add more details to the product and click Regenerate.

Q: Which languages and marketplaces does Listing Content support?
A: Listing Content is written in English by default and is built for Etsy listings. Support for other languages and other marketplaces is coming soon.

## Batches and product import

Q: What is a batch?
A: A batch groups products with shared defaults such as niche and product type. Workflows pick one product from a batch in Product Input, and design steps run for the whole batch.

Q: How do I import products from Excel?
A: Open a batch and import an .xlsx file. The app reads the worksheet named Products (or the first worksheet). Required columns: Product name, Product type, Niche and Keywords. Optional columns: Description, Notes, Design text (or Text, Slogan, Phrase) and Image prompt (or Prompt). Rows with problems are reported so you can fix them.

## API keys and connections

Q: Which services can I connect?
A: Google Gemini (listing content, design images and AI videos), Replicate (image generation), Ideogram (design images, needs a payment method and credits) and Printify (product publishing). Etsy needs an OAuth connection and cannot be added as an API key.

Q: When is my account ready?
A: When at least one connection is Connected for each of image generation, listing content and product publishing.

Q: What do the statuses mean?
A: Connected means the latest check succeeded. Reconnect means the key is disabled, expired or failed its check. Needs attention covers everything else, such as a key that has never been checked.

Q: Does checking an API key cost money?
A: No. APCS checks a key with a lightweight request that only reads basic information from the provider, such as the list of models or your account. It does not generate designs or videos and does not publish anything.

Q: Is my API key safe?
A: Yes. Your key is encrypted before it is stored and is never shown again in full; only the last four characters are displayed. APCS decrypts it on the server only when it needs to call the provider for you, and the key is never sent back to your browser. You can edit or delete a connection at any time.

Q: Why does APCS need my own API key?
A: APCS uses your own provider accounts to generate designs, videos and listing content, so usage is billed by the provider to you and you stay in control of your keys and spending.

## Using the assistant

Q: What can the assistant do?
A: Answer questions about the app, look up your workflows, runs, batches, usage and plan, explain why a run failed, propose changes to the workflow you have open, and prepare actions such as starting a run.

Q: Will the assistant change things without asking?
A: No. Canvas changes are applied only when you click Apply to canvas, and you still need to Save. Starting a run or approving, rejecting, retrying or cancelling a run requires you to click Confirm. Paid AI generation must be confirmed in the workflow screen.

Q: Why did my confirmation expire?
A: Prepared actions expire after 15 minutes. Ask the assistant again.

Q: Can I ask for several things in one message?
A: Yes. For example, ask a question and request a change at the same time. The assistant answers the question and prepares each change. When a step name in your message matches more than one step on the canvas, it asks which one you mean.

## Your data and privacy

Q: Where is my data stored?
A: Your products, batches, workflows and listing content are stored in the APCS database. Your images, mockups and videos are stored in private cloud media storage. Files are opened only through short-lived secure links that expire after a few minutes.

Q: Who can see my products and designs?
A: Only you, through your own account. Other sellers cannot see your batches, products, designs, mockups, videos or listings.

Q: Can I delete my data?
A: Yes. You can delete batches, products, workflows and assistant chats, and you can delete an API key connection, which also erases the stored key. Deleted items are removed from your account. A batch that has an active job cannot be deleted until the job finishes.

Q: How long is my data kept?
A: APCS does not delete your data automatically on a schedule. Your data stays available in your account until you delete it.

## Market opportunities

Q: What are Market Opportunities?
A: Market Opportunities suggest niches and product ideas worth your attention, based on public Etsy listing signals such as trends, engagement, seasonality and competition. Each opportunity has a score, a confidence level and an explanation of why it fits you.

Q: How do I get opportunities that fit my shop?
A: Open Market Opportunities and fill in your research profile: your shop goal, target audiences, preferred and excluded categories, preferred keywords and your price range. Then refresh the ranking. Opportunities are ranked by how well they fit your profile.

Q: What can I do with an opportunity?
A: Open it to see the explanation and recommendations, ask for an analysis, and save it or dismiss it so your list stays relevant.

Q: Does a high score guarantee sales?
A: No. The score is based on signals APCS can observe, not a prediction of sales or revenue. Use it to choose where to focus, then test your idea.

## Getting help and support

Q: How do I contact support?
A: Open Support in the app to create a support ticket. You can follow the ticket, reply to the support team and see their answers on the same page.

Q: Can I rate the support I received?
A: Yes. You can leave a satisfaction rating on your ticket.

Q: Can I get help inside the app without a ticket?
A: Yes. Ask the assistant for quick answers about how APCS works, your workflows, runs, usage and plan.
