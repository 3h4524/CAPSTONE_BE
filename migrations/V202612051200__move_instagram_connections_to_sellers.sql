CREATE TABLE public.instagram_integrations (
    id uuid DEFAULT public.uuid_generate_v4() NOT NULL,
    owner_user_id uuid NOT NULL,
    instagram_account_id character varying(255) NOT NULL,
    instagram_username character varying(255),
    access_token_encrypted text NOT NULL,
    access_token_last4 character varying(4),
    access_token_expires_at timestamp with time zone,
    is_default boolean DEFAULT false NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    last_checked_at timestamp with time zone,
    last_check_succeeded boolean,
    created_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    updated_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    deleted_at timestamp with time zone,
    CONSTRAINT instagram_integrations_pkey PRIMARY KEY (id),
    CONSTRAINT instagram_integrations_owner_user_id_fkey FOREIGN KEY (owner_user_id)
        REFERENCES public.users(id) ON DELETE CASCADE
);

CREATE TABLE public.instagram_integration_users (
    instagram_integration_id uuid NOT NULL,
    user_id uuid NOT NULL,
    role character varying(30) DEFAULT 'publisher'::character varying NOT NULL,
    created_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    CONSTRAINT instagram_integration_users_pkey PRIMARY KEY (instagram_integration_id, user_id),
    CONSTRAINT instagram_integration_users_integration_id_fkey FOREIGN KEY (instagram_integration_id)
        REFERENCES public.instagram_integrations(id) ON DELETE CASCADE,
    CONSTRAINT instagram_integration_users_user_id_fkey FOREIGN KEY (user_id)
        REFERENCES public.users(id) ON DELETE CASCADE,
    CONSTRAINT instagram_integration_users_role_check CHECK (role IN ('publisher', 'manager'))
);

CREATE UNIQUE INDEX ux_instagram_integrations_account_id
    ON public.instagram_integrations (instagram_account_id)
    WHERE deleted_at IS NULL;

CREATE INDEX idx_instagram_integrations_owner
    ON public.instagram_integrations (owner_user_id)
    WHERE deleted_at IS NULL;

CREATE INDEX idx_instagram_integration_users_user
    ON public.instagram_integration_users (user_id);

CREATE UNIQUE INDEX ux_instagram_integrations_default_owner
    ON public.instagram_integrations (owner_user_id)
    WHERE deleted_at IS NULL AND is_default = true;

COMMENT ON TABLE public.instagram_integrations IS
    'Seller-owned Instagram connections. Access tokens are application-encrypted and never exposed through API responses.';

COMMENT ON TABLE public.instagram_integration_users IS
    'Users allowed to publish through a seller-owned Instagram connection.';
