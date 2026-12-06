"""Run authoritative crafting with a host and two clients in isolated ENet processes."""
from run_trading_transport import main


if __name__ == "__main__":
    raise SystemExit(main(crafting=True))
