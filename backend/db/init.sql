\set ON_ERROR_STOP on
SELECT format('CREATE ROLE %I LOGIN PASSWORD %L', 'genie_' || suffix,
              pg_read_file('/run/secrets/' || secret))
FROM (VALUES ('shared','shared'), ('dev_01','dev01'), ('dev_02','dev02')) AS roles(suffix,secret)
\gexec

CREATE DATABASE genie_shared;
CREATE DATABASE genie_dev_01 OWNER genie_dev_01;
CREATE DATABASE genie_dev_02 OWNER genie_dev_02;
REVOKE CONNECT ON DATABASE postgres, template1, genie_shared, genie_dev_01, genie_dev_02 FROM PUBLIC;
GRANT CONNECT ON DATABASE genie_shared TO genie_shared;

\connect genie_shared
\i /opt/genie/vector.sql
GRANT SELECT, INSERT, UPDATE ON genie_post_embeddings TO genie_shared;

\connect genie_dev_01
\i /opt/genie/vector.sql
ALTER TABLE genie_post_embeddings OWNER TO genie_dev_01;

\connect genie_dev_02
\i /opt/genie/vector.sql
ALTER TABLE genie_post_embeddings OWNER TO genie_dev_02;
