package safety

import (
	"context"
	"testing"
	"time"

	"mini-cage-relay/internal/exitpolicy"
	"mini-cage-relay/internal/mihomo"
)

func TestReportAuthorizesFailClosed(t *testing.T) {
	now := time.Now().UTC()
	rep := Report{
		Policy:    PolicyVersion,
		ID:        "abc123",
		CreatedAt: now,
	}
	for _, id := range RequiredCheckIDs {
		rep.Checks = append(rep.Checks, Check{
			ID:        id,
			Title:     id,
			State:     exitpolicy.Passed,
			Critical:  true,
			Evidence:  "ok",
			CheckedAt: now,
		})
	}
	if err := rep.Authorizes(now.Add(time.Minute)); err != nil {
		t.Fatalf("expected report to authorize, got error: %v", err)
	}

	// Expire report -> must reject
	if err := rep.Authorizes(now.Add(ReportLifetime + time.Minute)); err == nil {
		t.Fatalf("expected expired report to fail authorization")
	}

	// Fail one critical check -> must reject
	rep.Checks[3].State = exitpolicy.Failed
	if err := rep.Authorizes(now.Add(time.Minute)); err == nil {
		t.Fatalf("expected failed critical check to reject authorization")
	}
}

func TestGatewayFailClosedAllowsProxyIPv6WithZeroDirect(t *testing.T) {
	c := NewChecker(CheckerConfig{
		FetchGateway: func(ctx context.Context) (*mihomo.Status, error) {
			return &mihomo.Status{
				Running: true,
				State: mihomo.State{
					Mode:             "subscription",
					ChainEnabled:     true,
					ZeroDirectRules:  true,
					IPv6Disabled:     false,
					ProxyIPv6Allowed: true,
				},
			}, nil
		},
	}, exitpolicy.DefaultPolicy())

	_, chk := c.checkGatewayFailClosed(context.Background())
	if chk.State != exitpolicy.Passed {
		t.Fatalf("expected fail_closed to pass when ZeroDirectRules=true & ProxyIPv6Allowed=true, got %s (%s)", chk.State, chk.Evidence)
	}

	// Must still fail if ZeroDirectRules is false
	c.cfg.FetchGateway = func(ctx context.Context) (*mihomo.Status, error) {
		return &mihomo.Status{
			Running: true,
			State: mihomo.State{
				Mode:             "subscription",
				ZeroDirectRules:  false,
				ProxyIPv6Allowed: true,
			},
		}, nil
	}
	_, chk = c.checkGatewayFailClosed(context.Background())
	if chk.State != exitpolicy.Failed {
		t.Fatalf("expected fail_closed to fail when ZeroDirectRules=false, got %s", chk.State)
	}
}
