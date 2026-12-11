CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE IF NOT EXISTS genie_post_embeddings (
    post_id uuid NOT NULL,
    model_key text NOT NULL,
    content_hash text NOT NULL,
    embedding vector NOT NULL,
    PRIMARY KEY (post_id, model_key)
);
