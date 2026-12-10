# VN Library phone inbox, hosted mode (Railway or any Docker host). Standard library only: nothing to install.
# Settings come from environment variables (see "Hosted mode" in vnl_inbox.py and README.md); the queue lives on the volume at /data.
FROM python:3.12-slim

ENV PYTHONUNBUFFERED=1 \
    PYTHONDONTWRITEBYTECODE=1

WORKDIR /app
COPY vnl_inbox.py /app/vnl_inbox.py
# v1.41 the Telegram Mini App (static page served by the same process at /app/)
COPY webapp/ /app/webapp/

# Runs as root so it can write the Railway volume (mounted root-owned at /data); the image holds no secrets.
CMD ["python3", "-I", "/app/vnl_inbox.py", "serve"]
