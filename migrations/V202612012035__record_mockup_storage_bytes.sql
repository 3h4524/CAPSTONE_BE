-- Existing assets stay unknown until Cloudinary inventory supplies their size.
ALTER TABLE public.mockup_images
    ADD COLUMN storage_bytes bigint,
    ADD CONSTRAINT chk_mockup_images_storage_bytes
        CHECK (storage_bytes IS NULL OR storage_bytes > 0);
