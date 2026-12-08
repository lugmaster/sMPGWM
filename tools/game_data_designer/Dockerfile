FROM docker.io/library/python:3.14-slim

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    DESIGNER_DATABASE=/data/designer.sqlite3 \
    DESIGNER_SEED=/seed \
    DESIGNER_EXPORTS=/exports

WORKDIR /app
COPY requirements.txt /app/requirements.txt
RUN python -m pip install --no-cache-dir -r /app/requirements.txt
COPY . /app/tools/game_data_designer

EXPOSE 8766
CMD ["python", "-m", "uvicorn", "tools.game_data_designer.app:create_app", "--factory", "--host", "0.0.0.0", "--port", "8766", "--workers", "1"]
