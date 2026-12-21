# API keys and connections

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
