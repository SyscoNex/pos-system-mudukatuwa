import { AuthWorkspace } from "@/components/auth-workspace";
import { notFound } from "next/navigation";
import { reportNames } from "@/lib/report-names";

export const dynamic = "force-dynamic";
export default async function Page({
  params,
}: {
  params: Promise<{ report?: string[] }>;
}) {
  const { report } = await params;
  const key = report?.[0];
  if (
    report &&
    (report.length !== 1 || !key || !Object.hasOwn(reportNames, key))
  )
    notFound();
  return <AuthWorkspace mode="reports" reportKey={key} />;
}
