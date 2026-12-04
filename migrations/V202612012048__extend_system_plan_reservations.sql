ALTER TABLE public.system_ai_clip_reservations
    ADD COLUMN units integer NOT NULL DEFAULT 1 CHECK (units > 0),
    DROP CONSTRAINT chk_system_ai_reservation_kind,
    ADD CONSTRAINT chk_system_ai_reservation_kind
        CHECK (kind IN ('clip', 'keyframe', 'seo', 'lifestyle', 'zip', 'listing', 'standard_video', 'design', 'mockup'));
