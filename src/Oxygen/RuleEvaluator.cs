using System.Collections.Generic;

namespace Oxygen
{
    /// <summary>判断版本 JSON 中的 rules 是否允许（当前平台）。</summary>
    public static class RuleEvaluator
    {
        public static bool Allows(List<Rule> rules, bool demo = false)
        {
            if (rules == null || rules.Count == 0) return true;
            bool allowed = false;
            foreach (var rule in rules)
            {
                if (Matches(rule, demo))
                {
                    allowed = string.Equals(rule.Action, "allow", System.StringComparison.OrdinalIgnoreCase);
                }
            }
            return allowed;
        }

        private static bool Matches(Rule rule, bool demo)
        {
            if (rule.Os != null)
            {
                if (!string.IsNullOrEmpty(rule.Os.Name) &&
                    !string.Equals(rule.Os.Name, Util.OsName(), System.StringComparison.OrdinalIgnoreCase))
                    return false;
                if (!string.IsNullOrEmpty(rule.Os.Arch) &&
                    !string.Equals(rule.Os.Arch, Util.OsArch(), System.StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            if (rule.Features != null)
            {
                foreach (var kv in rule.Features)
                {
                    if (kv.Key == "is_demo_user")
                        return demo;
                    if (kv.Key == "has_custom_resolution")
                        return false;
                }
            }
            return true;
        }
    }
}