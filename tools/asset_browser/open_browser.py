"""Refresh the icon catalog and open the local picker in the default browser."""
import subprocess
import sys
import webbrowser
from pathlib import Path


def main():
    directory = Path(__file__).resolve().parent
    subprocess.run([sys.executable, str(directory / 'build_catalog.py')], check=True)
    url = (directory / 'index.html').as_uri()
    if not webbrowser.open(url):
        print(f'Open this file in your browser: {url}')


if __name__ == '__main__':
    main()
