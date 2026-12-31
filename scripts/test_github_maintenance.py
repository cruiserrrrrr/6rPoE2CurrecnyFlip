import unittest
from github_maintenance import artifact_plan, download_counts, release_plan


def run(identifier, status="completed", conclusion="success", path="build.yml", branch="main"):
    return dict(id=identifier, workflow_id=1, status=status, conclusion=conclusion,
                path=f".github/workflows/{path}", head_branch=branch, created_at=f"2026-12-{identifier:02}T00:00:00Z")


def artifact(identifier):
    return dict(id=identifier, workflow_run={"id": identifier}, expired=False)


def release(version, complete=True, draft=False):
    return dict(tag_name=f"v{version}", draft=draft, assets=[
        dict(id=1, name=f"6rFlip-{version}-win-x64.zip", size=10 if complete else 0,
             state="uploaded", download_count=3),
        dict(id=2, name="SHA256SUMS.txt", size=10, state="uploaded", download_count=5)])


class MaintenanceTests(unittest.TestCase):
    def test_artifacts_keep_last_success_failure_and_active_runs(self):
        runs = [run(1), run(2), run(3, conclusion="failure"), run(4, status="in_progress", conclusion=None)]
        self.assertEqual([a["id"] for a in artifact_plan([artifact(i) for i in range(1, 6)], runs)], [1])

    def test_pull_request_does_not_replace_main_build(self):
        runs = [run(1), run(2), run(3, branch="feature")]
        self.assertEqual([a["id"] for a in artifact_plan([artifact(i) for i in range(1, 4)], runs)], [1])

    def test_unknown_workflows_are_untouched(self):
        self.assertEqual(artifact_plan([artifact(1), artifact(2)], [run(1, path="custom.yml"), run(2, path="custom.yml")]), [])

    def test_release_order_is_numeric_and_drafts_are_preserved(self):
        old, latest, draft = release("0.1.9"), release("0.1.24"), release("0.1.25", draft=True)
        self.assertEqual(release_plan([old, draft, latest]), [old])

    def test_incomplete_latest_release_blocks_deletion(self):
        with self.assertRaises(ValueError):
            release_plan([release("0.1.23"), release("0.1.24", complete=False)])

    def test_downloads_keep_removed_assets_and_do_not_double_count(self):
        counts = download_counts([release("0.1.24")], {"99": 20, "1": 2})
        self.assertEqual(counts, {"99": 20, "1": 3})
        self.assertEqual(download_counts([release("0.1.24")], counts), counts)
        self.assertEqual(download_counts([], counts), counts)


if __name__ == "__main__":
    unittest.main()
