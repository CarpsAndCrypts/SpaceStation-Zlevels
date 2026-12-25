#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionRuleManagement
 {
     ///<summary>
     /// Defines a class which must own CollisionRules.
     ///</summary>
     public interface ICollisionRulesOwner
     {
         ///<summary>
         /// Collision rules owned by the object.
         ///</summary>
         CollisionRules CollisionRules { get; set; }
     }
 }