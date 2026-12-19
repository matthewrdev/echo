#!/usr/bin/env bash
# Exercise the local worker lifecycle against disposable photos and an isolated registry.
set -euo pipefail
cd "$(dirname "$0")/.."
cli="$PWD/source/engine/Echo.Cli/bin/Release/net11.0/echo"
fixtures="$PWD/tests/Echo.Tests/bin/Release/net11.0/Echo.Tests"
python3 - "$cli" "$fixtures" <<'PY'
import hashlib, http.client, json, os, pathlib, ssl, subprocess, sys, tempfile, time, uuid
from urllib.parse import urlparse

cli, fixtures = sys.argv[1:]
with tempfile.TemporaryDirectory(prefix="eh-", dir="/tmp") as temp:
    directory = pathlib.Path(temp)
    os.environ["ECHO_HOST_HOME"] = str(directory / "host")
    def invoke(*args, success=True):
        result = subprocess.run([cli, *args], capture_output=True, timeout=45)
        if success:
            assert result.returncode == 0, result.stderr
            return json.loads(result.stdout)
        assert result.returncode != 0
        return result.stderr
    def wait(job_id, states):
        for _ in range(120):
            job = invoke("jobs", "inspect", job_id)
            if job["state"] in states:
                return job
            time.sleep(.1)
        raise AssertionError(job)
    project = directory / "demo" / "demo.echo"
    subprocess.run([fixtures, "--mobile-alignment-fixture", directory / "photos"], check=True)
    invoke("project", "init", project)
    invoke("--project", project, "images", "import", directory / "photos", "--events", "none", "--json")
    def submit(*options):
        return invoke("jobs", "submit", "--project", project, *options)["id"]
    def mobile_request(method, job_id=None):
        with subprocess.Popen([cli, "--project", project, "mobile", "receive", "--stdio"],
                              stdin=subprocess.PIPE, stdout=subprocess.PIPE) as receiver:
            try:
                pairing = json.loads(receiver.stdout.readline())
                port = urlparse(pairing["addresses"][0]).port
                # The receiver uses an ephemeral certificate. Pin it before transmitting the session token.
                context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
                context.check_hostname = False
                context.verify_mode = ssl.CERT_NONE
                connection = http.client.HTTPSConnection("127.0.0.1", port, context=context, timeout=10)
                connection.connect()
                certificate = connection.sock.getpeercert(binary_form=True)
                assert hashlib.sha256(certificate).hexdigest() == pairing["certificateSha256"]
                route = "/v1/processing" + ("?jobId=" + job_id if job_id else "")
                connection.request(method, route, headers={"Authorization": "Bearer " + pairing["token"]})
                response = connection.getresponse()
                assert response.status == 200, response.status
                return json.load(response)
            finally:
                receiver.stdin.close()
                receiver.wait(timeout=15)
    try:
        invoke("host", "pause")
        remote = str(uuid.uuid4())
        assert mobile_request("POST", remote)["state"] == "running"
        assert mobile_request("GET")["jobId"] == remote
        assert mobile_request("DELETE", remote)["state"] == "cancelled"
        stale = submit("--revision", "999999")
        cancelled = submit()
        assert invoke("jobs", "cancel", cancelled)["state"] == "cancelled"
        run = submit("--target", "features")
        assert invoke("jobs", "inspect", run)["state"] == "queued"
        invoke("host", "stop", success=False)
        invoke("host", "resume")
        assert "changed" in wait(stale, {"failed"})["message"]
        complete = wait(run, {"completed"})
        assert complete["runId"] and complete["progress"] == 1
        events = subprocess.check_output([cli, "jobs", "follow", run], timeout=10)
        assert json.loads(events.splitlines()[-1])["type"] == "runCompleted"
        synchronous = invoke("--project", project, "run", "start", "--target", "features", "--json")
        assert synchronous["status"] == "completed"
        assert invoke("jobs", "list")[-1]["runId"] == synchronous["id"]
        active = submit("--target", "export")
        wait(active, {"running"})
        assert invoke("jobs", "pause", active)["state"] == "paused"
        assert invoke("jobs", "resume", active)["state"] == "running"
        invoke("jobs", "cancel", active)
        wait(active, {"cancelled"})
        invoke("host", "stop")
        invoke("host", "start")
        assert invoke("jobs", "inspect", run)["runId"] == complete["runId"]
        print("Host queue, revision guard, worker, replay, cancellation and persistence passed.")
    finally:
        for job in invoke("jobs", "list"):
            if job["state"] in {"queued", "running", "paused"}:
                invoke("jobs", "cancel", job["id"])
            if job["exitCode"] is None:
                wait(job["id"], {"cancelled", "failed", "completed"})
        invoke("host", "stop")
PY
