"""Build the archive replay and exercise the chart in a disposable kind cluster."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[2]
CHART = ROOT / "deploy/helm/transitpulse"
FIXTURE = ROOT / "tests/TransitPulse.Replay.Tests/Fixtures/hsl-tram-9-hour"
# mirror.gcr.io: Docker Hub pull-through so CI avoids Hub 429 on shared GHA IPs.
NODE = "mirror.gcr.io/kindest/node:v1.36.4@sha256:099e049362a1526b2db71494e1947aae99bd16290d7c895f2b7ea312e3cbfaed"
APP = "transitpulse/replay:smoke"
WEB = "transitpulse/web:smoke"


def run(*args):
    env = None
    if args[0] == "helm":
        # Helm connection overrides take precedence over a private kubeconfig.
        env = {k: v for k, v in os.environ.items() if not k.startswith("HELM_KUBE")}
    subprocess.run(args, cwd=ROOT, check=True, env=env)


def docker_build(*args):
    """Retry docker build: Hub/mirror 429s are often transient across parallel CI jobs."""
    delay = 2
    for attempt in range(1, 4):
        try:
            run("docker", "build", *args)
            return
        except subprocess.CalledProcessError:
            if attempt == 3:
                raise
            print(f"docker build failed (attempt {attempt}/3); retrying in {delay}s", flush=True)
            time.sleep(delay)
            delay *= 2


def build(directory):
    app = directory / "app"
    for service in ("Api", "Worker", "Processor", "Ingestor"):
        run("dotnet", "publish", f"src/TransitPulse.{service}", "-c", "Release",
            "-r", "linux-x64", "--self-contained", "false", "-p:UseAppHost=false", "-p:PublishAot=false",
            "-o", app / service)
    shutil.copytree(FIXTURE / "archive", app / "archive")
    snapshot = app / "gtfs/hsl/2026-11-03T1433Z.zip"
    snapshot.parent.mkdir(parents=True)
    with zipfile.ZipFile(snapshot, "w", zipfile.ZIP_DEFLATED) as archive:
        for path in sorted((FIXTURE / "gtfs").glob("*.txt")):
            archive.write(path, path.name)
    snapshot.with_suffix(".zip.sha256").write_text(hashlib.sha256(snapshot.read_bytes()).hexdigest())
    docker_build("-t", APP, "-f", CHART.parent / "Dockerfile.app", app)

    web = directory / "web"
    shutil.copytree(ROOT / "web/dist", web / "dist")
    shutil.copyfile(ROOT / "deploy/demo/Caddyfile", web / "Caddyfile")
    docker_build("-t", WEB, "-f", CHART.parent / "Dockerfile.web", web)


def diagnostics(context, kubeconfig):
    def kubectl(*args, capture=False):
        try:
            return subprocess.run(
                ["kubectl", "--kubeconfig", kubeconfig, "--context", context, "-n", "demo", *args],
                stdout=subprocess.PIPE if capture else None, timeout=10)
        except (OSError, subprocess.TimeoutExpired) as error:
            print(f"Diagnostics unavailable: {error}", flush=True)
            return None

    kubectl("get", "pods", "-o", "wide")
    kubectl("get", "events", "--field-selector=type=Warning")
    result = kubectl("get", "pods", "-o", "json", capture=True)
    if not result or result.returncode:
        return
    for pod in json.loads(result.stdout)["items"]:
        status = pod.get("status", {})
        for container in status.get("initContainerStatuses", []) + status.get("containerStatuses", []):
            name = pod["metadata"]["name"]
            logs = ["logs", name, "-c", container["name"], "--prefix", "--tail=50"]
            if container.get("restartCount", 0):
                print(f"Previous instance of {name}/{container['name']}", flush=True)
                kubectl(*logs, "--previous")
            if "waiting" not in container.get("state", {}):
                kubectl(*logs)


def smoke(directory):
    name = "tp-" + uuid.uuid4().hex[:10]
    context = f"kind-{name}"
    kubeconfig = directory / "kubeconfig"
    helm = ["helm", "--kubeconfig", kubeconfig, "--kube-context", context, "-n", "demo"]
    config = []
    if subprocess.check_output(["docker", "info", "--format", "{{.CgroupVersion}}"]).strip() == b"1":
        config = ["--config", CHART.parent / "kind-cgroup-v1.yaml"]
    try:
        run("kind", "create", "cluster", "--name", name, "--image", NODE,
            "--kubeconfig", kubeconfig, "--wait", "120s", *config)
        run("kind", "load", "docker-image", "--name", name, APP, WEB)
        run(*helm, "install", "demo", CHART, "--create-namespace",
            "--wait", "--wait-for-jobs", "--timeout", "10m")
        run(*helm, "test", "demo", "--logs", "--timeout", "3m")
        run(*helm, "uninstall", "demo", "--wait")
    except subprocess.CalledProcessError:
        if kubeconfig.is_file():
            diagnostics(context, kubeconfig)
        raise
    finally:
        run("kind", "delete", "cluster", "--name", name, "--kubeconfig", kubeconfig)


if __name__ == "__main__":
    run("helm", "lint", CHART, "--strict")
    with tempfile.TemporaryDirectory() as temp:
        build(Path(temp))
        smoke(Path(temp))
